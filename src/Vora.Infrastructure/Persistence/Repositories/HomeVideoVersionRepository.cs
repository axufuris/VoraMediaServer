using Microsoft.EntityFrameworkCore;
using Vora.Application.Analysis;
using Vora.Application.Media.HomeVideos;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Enums;
using Vora.Plugins;
using Vora.Plugins.Providers.Local;

namespace Vora.Infrastructure.Persistence.Repositories;

public class HomeVideoVersionRepository(VoraDbContext context) : IHomeVideoVersionRepository
{
    private static readonly TimeSpan SilentSession = TimeSpan.FromMinutes(5);

    public async Task<HomeVideoLibrary?> GetLibraryAsync(Guid libraryId)
    {
        var folders = await context.MediaLibraries
            .AsNoTracking()
            .Where(l => l.Id == libraryId && l.Type == LibraryType.HomeVideo)
            .Select(l => l.FolderPaths)
            .FirstOrDefaultAsync();
        if (folders == null) return null;

        var playingSince = DateTime.UtcNow - SilentSession;
        var playing = (await context.StreamSessions
            .AsNoTracking()
            .Where(s => s.EndedAt == null && s.LastPingAt > playingSince && s.MediaItem.LibraryId == libraryId)
            .Select(s => s.MediaItemId)
            .ToListAsync()).ToHashSet();
        var files = (await context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItem is Movie && p.MediaItem.LibraryId == libraryId && p.MediaItem.MissingSince == null)
            .OrderBy(p => p.FilePath)
            .Select(p => new { p.MediaItemId, p.FilePath, p.Duration, p.Resolution })
            .ToListAsync())
            .ToLookup(p => p.MediaItemId, p => new HomeVideoFile(p.FilePath, p.Duration, VideoResolution.Height(p.Resolution)));
        var videos = await context.Set<Movie>()
            .AsNoTracking()
            .Where(m => m.LibraryId == libraryId && m.MissingSince == null)
            .Select(m => new { m.Id, m.Title, m.AddedAt, m.LockedFields })
            .ToListAsync();

        return new HomeVideoLibrary(folders, videos
            .Select(m => new HomeVideo(m.Id, m.Title, m.AddedAt, m.LockedFields.Any(HomeVideoVersionManager.IsKeptApartLock), playing.Contains(m.Id), files[m.Id].ToList()))
            .ToList());
    }

    public Task<Guid?> GetHomeVideoLibraryOfAsync(Guid mediaItemId) =>
        context.Set<Movie>()
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId && m.Library.Type == LibraryType.HomeVideo)
            .Select(m => (Guid?)m.LibraryId)
            .FirstOrDefaultAsync();

    public async Task<List<(Guid Id, HomeVideoFile File)>> GetFilesAsync(Guid mediaItemId) =>
        (await context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItemId == mediaItemId)
            .Select(p => new { p.Id, p.FilePath, p.Duration, p.Resolution })
            .ToListAsync())
        .Select(p => (p.Id, new HomeVideoFile(p.FilePath, p.Duration, VideoResolution.Height(p.Resolution))))
        .ToList();

    public async Task MergeAsync(Guid keeperId, Guid duplicateId, string title)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync();

        var keeper = await context.Set<Movie>().FirstAsync(m => m.Id == keeperId);
        var duplicate = await context.Set<Movie>().FirstAsync(m => m.Id == duplicateId);

        if (!keeper.IsLocked(nameof(keeper.Title)))
        {
            if (keeper.SortTitle == keeper.Title) keeper.SortTitle = title;
            keeper.Title = title;
        }
        var movesMarkers = duplicate.IsLocked(MarkerLock.Field) && !keeper.IsLocked(MarkerLock.Field);
        TakeDetails(keeper, duplicate);

        await ItemMerge.MoveUserDataAsync(context, duplicateId, keeperId);
        await ItemMerge.MoveCollectionMembershipsAsync(context, duplicateId, keeperId);
        await context.SaveChangesAsync();

        await MoveFilesAsync(duplicateId, keeperId);
        await MoveListsAsync(duplicateId, keeperId);
        if (movesMarkers)
        {
            await context.MediaItemMarkers.Where(k => k.MediaItemId == keeperId).ExecuteDeleteAsync();
            await context.MediaItemMarkers.Where(k => k.MediaItemId == duplicateId).ExecuteUpdateAsync(s => s.SetProperty(k => k.MediaItemId, keeperId));
        }

        context.ChangeTracker.Clear();
        await context.Set<Movie>().Where(m => m.Id == duplicateId).ExecuteDeleteAsync();
        await transaction.CommitAsync();
    }

    public async Task<List<Guid>> SplitAsync(Guid mediaItemId, IReadOnlyList<HomeVideoToAdd> videos)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync();

        var kept = await context.Set<Movie>().FirstAsync(m => m.Id == mediaItemId);
        kept.LockField(HomeVideoVersionManager.KeptApartLock);
        ForgetPicturesMadeFrom(kept, videos.Select(v => v.FileId).ToList());
        ForgetGeneratedFiles(kept);
        await MarkUnreadAsync(mediaItemId);

        var people = await context.VideoPersonTags.Where(t => t.MediaItemId == mediaItemId).Select(t => t.PersonId).ToListAsync();
        var added = new List<Guid>();
        foreach (var video in videos)
        {
            var movie = new Movie
            {
                Title = video.Title,
                SortTitle = video.Title,
                LibraryId = kept.LibraryId,
                AddedAt = kept.AddedAt,
                ReleaseDate = video.Date,
                ContentRating = kept.ContentRating,
                LockedFields = [HomeVideoVersionManager.KeptApartLock]
            };
            if (kept.IsLocked(nameof(kept.ContentRating))) movie.LockField(nameof(movie.ContentRating));
            context.Add(movie);
            context.VideoPersonTags.AddRange(people.Select(personId => new VideoPersonTag { PersonId = personId, MediaItemId = movie.Id }));
            await context.SaveChangesAsync();
            await context.MediaParts.Where(p => p.Id == video.FileId).ExecuteUpdateAsync(s => s.SetProperty(p => p.MediaItemId, movie.Id));
            added.Add(movie.Id);
        }

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        await transaction.CommitAsync();
        return added;
    }

    public async Task AllowMergingAsync(IReadOnlyCollection<Guid> mediaItemIds)
    {
        var videos = await context.Set<Movie>().Where(m => mediaItemIds.Contains(m.Id)).ToListAsync();
        foreach (var video in videos) video.UnlockField(HomeVideoVersionManager.KeptApartLock);
        await context.SaveChangesAsync();
    }

    private void TakeDetails(Movie keeper, Movie duplicate)
    {
        TakeLockedFields(keeper, duplicate);

        keeper.Overview ??= duplicate.Overview;
        keeper.Tagline ??= duplicate.Tagline;
        keeper.ContentRating ??= duplicate.ContentRating;
        keeper.ServerAdminRating ??= duplicate.ServerAdminRating;
        keeper.BackgroundUrl ??= duplicate.BackgroundUrl;
        keeper.LogoUrl ??= duplicate.LogoUrl;
        if (keeper.PosterUrl == null) TakePoster(keeper, duplicate);
        if (!keeper.IsLocked(nameof(keeper.ReleaseDate)) && (keeper.ReleaseDate == null || duplicate.ReleaseDate < keeper.ReleaseDate))
        {
            keeper.ReleaseDate = duplicate.ReleaseDate;
        }

        var contentAdded = duplicate.LastContentAddedAt ?? duplicate.AddedAt;
        if (keeper.LastContentAddedAt == null || keeper.LastContentAddedAt < contentAdded) keeper.LastContentAddedAt = contentAdded;
        ForgetGeneratedFiles(keeper);
    }

    private void TakeLockedFields(Movie keeper, Movie duplicate)
    {
        var from = context.Entry(duplicate);
        var to = context.Entry(keeper);
        foreach (var field in duplicate.LockedFields.Where(field => !keeper.IsLocked(field)).ToList())
        {
            if (field.Equals(nameof(keeper.PosterUrl), StringComparison.OrdinalIgnoreCase))
            {
                TakePoster(keeper, duplicate);
            }
            else if (from.Metadata.GetProperties().FirstOrDefault(p => p.Name.Equals(field, StringComparison.OrdinalIgnoreCase)) is { } property)
            {
                to.Property(property.Name).CurrentValue = from.Property(property.Name).CurrentValue;
            }
            else if (MediaMatchManager.IsIdentityLock(field))
            {
                keeper.TmdbId = duplicate.TmdbId;
                keeper.ImdbId = duplicate.ImdbId;
                keeper.TvdbId = duplicate.TvdbId;
            }
            else if (!field.Equals(MarkerLock.Field, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            keeper.LockField(field);
        }
    }

    private static void TakePoster(Movie keeper, Movie duplicate)
    {
        keeper.OriginalPosterUrl = duplicate.OriginalPosterUrl;
        keeper.PosterUrl = duplicate.OriginalPosterUrl ?? duplicate.PosterUrl;
    }

    private static void ForgetGeneratedFiles(Movie video)
    {
        video.LastOverlayGeneratedAt = null;
        video.VideoThumbnailSpriteVersion = null;
    }

    private static void ForgetPicturesMadeFrom(Movie video, IReadOnlyCollection<Guid> fileIds)
    {
        bool ComesFromOne(string? url) => url != null && fileIds.Any(id => url.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase));

        if (!video.IsLocked(nameof(video.PosterUrl)) && (ComesFromOne(video.OriginalPosterUrl) || ComesFromOne(video.PosterUrl)))
        {
            video.PosterUrl = null;
            video.OriginalPosterUrl = null;
        }
        if (!video.IsLocked(nameof(video.BackgroundUrl)) && ComesFromOne(video.BackgroundUrl)) video.BackgroundUrl = null;
    }

    private Task MarkUnreadAsync(Guid mediaItemId) =>
        context.MediaParts.Where(p => p.MediaItemId == mediaItemId).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.LastAnalyzedAt, (DateTime?)null)
            .SetProperty(p => p.ThumbnailSourcePartId, (Guid?)null)
            .SetProperty(p => p.VideoThumbnailSpriteVersion, (string?)null));

    private async Task MoveFilesAsync(Guid fromId, Guid toId)
    {
        await context.MediaParts.Where(p => p.MediaItemId == fromId).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.MediaItemId, toId)
            .SetProperty(p => p.ThumbnailSourcePartId, (Guid?)null)
            .SetProperty(p => p.VideoThumbnailSpriteVersion, (string?)null));
        await context.Set<MediaExtra>().Where(e => e.MediaItemId == fromId).ExecuteUpdateAsync(s => s.SetProperty(e => e.MediaItemId, toId));

        var kept = context.MediaArtwork.Where(a => a.MediaItemId == toId);
        await context.MediaArtwork
            .Where(a => a.MediaItemId == fromId && !kept.Any(k => k.Url == a.Url && k.Kind == a.Kind))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.MediaItemId, toId));
    }

    private async Task MoveListsAsync(Guid fromId, Guid toId)
    {
        await context.StreamSessions.Where(h => h.MediaItemId == fromId).ExecuteUpdateAsync(s => s.SetProperty(h => h.MediaItemId, toId));

        var inPlaylists = context.Set<PlaylistItem>().Where(i => i.MediaItemId == toId);
        await context.Set<PlaylistItem>()
            .Where(i => i.MediaItemId == fromId && !inPlaylists.Any(k => k.PlaylistId == i.PlaylistId))
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.MediaItemId, toId));

        var onWatchlists = context.Set<UserWatchlistItem>().Where(w => w.MediaItemId == toId);
        await context.Set<UserWatchlistItem>()
            .Where(w => w.MediaItemId == fromId && !onWatchlists.Any(k => k.ProfileId == w.ProfileId))
            .ExecuteUpdateAsync(s => s.SetProperty(w => w.MediaItemId, toId));
        await context.Set<UserWatchlistItem>().Where(w => w.MediaItemId == fromId).ExecuteDeleteAsync();

        var tagged = context.VideoPersonTags.Where(t => t.MediaItemId == toId);
        await context.VideoPersonTags
            .Where(t => t.MediaItemId == fromId && !tagged.Any(k => k.PersonId == t.PersonId))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.MediaItemId, toId));

        var choices = context.ProfileTitlePlaybackChoices.Where(c => c.TitleId == toId);
        await context.ProfileTitlePlaybackChoices
            .Where(c => c.TitleId == fromId && !choices.Any(k => k.ProfileId == c.ProfileId && k.DeviceId == c.DeviceId))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.TitleId, toId));
    }
}
