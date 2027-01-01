using Microsoft.Extensions.Logging;
using Vora.Application.Books;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Iptv;
using Vora.Application.Iptv.ViewModels;
using Vora.Application.Media;
using Vora.Application.Media.SmartPlaylists;
using Vora.Application.Podcasts;
using Vora.Application.SmartLists.Dtos;
using Vora.Application.SmartLists.ViewModels;
using Vora.Application.Users;
using Vora.Domain.Entities.SmartLists;
using Vora.Domain.Enums;

namespace Vora.Application.SmartLists;

public interface ISmartListSourceResolver
{
    Task<List<SmartListEntryVM>> ResolveAsync(SmartList list, SmartListRulesDto? rules, SmartListViewer viewer);
}

public class SmartListSourceResolver(
    IChannelFavoriteRepository favoriteRepository,
    IUserManager userManager,
    IIptvEpgService epgService,
    IPodcastManager podcastManager,
    IMusicManager musicManager,
    IContinueListeningManager continueListening,
    IBookRepository books,
    IComicRepository comics,
    IReadingShelfRepository readingShelf,
    IIptvRepository iptvRepository,
    ILogger<SmartListSourceResolver> logger) : ISmartListSourceResolver
{
    private const int MaxPodcastFetch = 200;
    private const int MaxDays = 36500;

    public Task<List<SmartListEntryVM>> ResolveAsync(SmartList list, SmartListRulesDto? rules, SmartListViewer viewer) => list.Source switch
    {
        SmartListSource.FavoriteChannels => ResolveFavoritesAsync(list, viewer, IptvChannelKind.Tv),
        SmartListSource.FavoriteStations => ResolveFavoritesAsync(list, viewer, IptvChannelKind.Radio),
        SmartListSource.NewPodcastEpisodes => ResolvePodcastEpisodesAsync(list, rules, viewer),
        SmartListSource.RecentlyAddedMusic => ResolveAlbumsAsync(list, viewer),
        SmartListSource.RecentRecordings => ResolveRecordingsAsync(list, rules, viewer),
        SmartListSource.ContinueListening => ResolveContinueListeningAsync(list, viewer),
        SmartListSource.ContinueReading => ResolveContinueReadingAsync(list, viewer),
        SmartListSource.Reading => ResolveShelfAsync(ShelfQuery(list, rules, viewer), viewer),
        SmartListSource.NextInSeries => ResolveNextInSeriesAsync(ShelfQuery(list, rules, viewer), viewer),
        SmartListSource.FavoriteReading => ResolveShelfAsync(ShelfQuery(list, rules, viewer) with { Scope = ReadingShelfScope.Favorites }, viewer),
        SmartListSource.NewFromFavorites => ResolveShelfAsync(ShelfQuery(list, rules, viewer) with { Scope = ReadingShelfScope.FromFavorites, UnreadOnly = true }, viewer),
        _ => Task.FromResult(new List<SmartListEntryVM>())
    };

    private async Task<List<SmartListEntryVM>> ResolveFavoritesAsync(SmartList list, SmartListViewer viewer, IptvChannelKind kind)
    {
        if (viewer.ProfileId is not { } profileId)
        {
            return [];
        }

        var favorites = await favoriteRepository.GetFavoriteChannelsAsync(profileId, kind);
        if (favorites.Count == 0)
        {
            return [];
        }

        var canSeePlaylist = await PlaylistAccessAsync(viewer);
        var visible = favorites
            .Where(f => IsWatchable(f, canSeePlaylist))
            .GroupBy(f => f.Channel.ExternalChannelId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(f => f.AddedAt).First());

        var chosen = OrderFavorites(visible, list.SortBy).Take(list.MaxItems).ToList();
        var nowPlaying = kind == IptvChannelKind.Tv
            ? await NowPlayingAsync(viewer, chosen.Select(f => f.Channel.ExternalChannelId).ToList())
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        return chosen.Select(f => new SmartListEntryVM
        {
            Kind = kind == IptvChannelKind.Tv ? SmartListEntryKind.Channel : SmartListEntryKind.Station,
            Id = f.Channel.Id,
            Title = f.Channel.Name,
            Subtitle = nowPlaying.TryGetValue(f.Channel.ExternalChannelId, out var program) ? program : f.Channel.GroupTitle,
            ImageUrl = f.Channel.LogoUrl,
            Channel = IptvPlaylistView.ClientChannel(f.Channel, f.Channel.Playlist, epgService.GuideLogoFor)
        }).ToList();
    }

    private static bool IsWatchable(FavoriteChannel favorite, Func<Guid, bool> canSeePlaylist)
    {
        var channel = favorite.Channel;
        var playlist = channel.Playlist;
        return playlist.IsActive
            && !channel.IsHiddenByAdmin
            && channel.IsHealthy != false
            && (string.IsNullOrWhiteSpace(playlist.CountryFilter) || string.Equals(channel.CountryCode, playlist.CountryFilter, StringComparison.OrdinalIgnoreCase))
            && canSeePlaylist(channel.PlaylistId);
    }

    private static IEnumerable<FavoriteChannel> OrderFavorites(IEnumerable<FavoriteChannel> favorites, SmartListSortBy sortBy) => sortBy switch
    {
        SmartListSortBy.DateAddedDesc => favorites.OrderByDescending(f => f.AddedAt),
        SmartListSortBy.Random => favorites.OrderBy(_ => Random.Shared.Next()),
        _ => favorites.OrderBy(f => f.Channel.Name, StringComparer.OrdinalIgnoreCase)
    };

    private async Task<Func<Guid, bool>> PlaylistAccessAsync(SmartListViewer viewer)
    {
        if (viewer.AccountId is not { } accountId)
        {
            return _ => false;
        }

        var user = await userManager.GetUserAccountAsync(accountId);
        if (user == null)
        {
            return _ => false;
        }

        var profile = viewer.ProfileId is { } profileId ? user.Profiles.FirstOrDefault(p => p.Id == profileId) : null;
        return playlistId => IptvPlaylistAccess.Allows(user, profile, playlistId);
    }

    private async Task<Dictionary<string, string>> NowPlayingAsync(SmartListViewer viewer, List<string> externalChannelIds)
    {
        var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (viewer.AccountId is not { } accountId || viewer.ProfileId is not { } profileId || externalChannelIds.Count == 0)
        {
            return titles;
        }

        var now = DateTime.UtcNow;
        try
        {
            var guide = await epgService.GetFilteredGuideAsync(accountId, profileId, externalChannelIds, now, now.AddMinutes(1));
            foreach (var (channelId, programs) in guide)
            {
                var current = programs.FirstOrDefault(p => p.StartTime <= now && p.EndTime > now);
                if (current != null)
                {
                    titles[channelId] = current.Title;
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not read what is on now for the favorite channels row.");
        }

        return titles;
    }

    private async Task<List<SmartListEntryVM>> ResolvePodcastEpisodesAsync(SmartList list, SmartListRulesDto? rules, SmartListViewer viewer)
    {
        if (viewer.ProfileId is not { } profileId)
        {
            return [];
        }

        var unplayedOnly = rules?.UnwatchedOnly == true;
        var days = rules?.Days is > 0 ? rules.Days : null;
        var fetch = unplayedOnly ? Math.Min(list.MaxItems * 4, MaxPodcastFetch) : list.MaxItems;

        var episodes = await podcastManager.GetRecentEpisodesAsync(profileId, fetch, days);
        return episodes
            .Where(e => !unplayedOnly || !e.IsPlayed)
            .Take(list.MaxItems)
            .Select(e => new SmartListEntryVM
            {
                Kind = SmartListEntryKind.PodcastEpisode,
                Id = e.Id,
                Title = e.Title,
                Subtitle = e.ShowTitle,
                ImageUrl = e.ArtworkUrl ?? e.ShowArtworkUrl,
                PodcastEpisode = e
            })
            .ToList();
    }

    public static MusicAccessFilter WithinLibraries(MusicAccessFilter access, List<Guid> libraryIds)
    {
        if (libraryIds.Count == 0) return access;

        return new MusicAccessFilter
        {
            HasAllLibraryAccess = false,
            AllowedLibraryIds = access.HasAllLibraryAccess ? libraryIds.ToList() : libraryIds.Intersect(access.AllowedLibraryIds).ToList(),
            AllowedRatings = access.AllowedRatings,
            BlockUnratedContent = access.BlockUnratedContent
        };
    }

    private async Task<List<SmartListEntryVM>> ResolveAlbumsAsync(SmartList list, SmartListViewer viewer)
    {
        var sort = list.SortBy switch
        {
            SmartListSortBy.ReleaseDateDesc => AlbumSortOrder.Newest,
            SmartListSortBy.TopRated => AlbumSortOrder.Popular,
            SmartListSortBy.TitleAsc => AlbumSortOrder.Alphabetical,
            _ => AlbumSortOrder.RecentlyAdded
        };

        var page = await musicManager.GetAlbumsAsync(null, WithinLibraries(viewer.MusicAccess, list.LibraryIds), sort, 0, list.MaxItems);
        return page.Items.Select(a => new SmartListEntryVM
        {
            Kind = SmartListEntryKind.Album,
            Id = a.Id,
            Title = a.Title,
            Subtitle = a.AlbumArtist ?? a.ArtistName,
            ImageUrl = a.ArtworkUrl,
            Album = a
        }).ToList();
    }

    private static ReadingShelfQuery ShelfQuery(SmartList list, SmartListRulesDto? rules, SmartListViewer viewer) => new()
    {
        Kinds = ShownKinds(rules?.MediaTypes, viewer),
        LibraryIds = list.LibraryIds,
        ExcludedLibraryIds = viewer.ExcludedLibraryIds,
        Decade = rules?.Decade is >= 1 and <= 9980 ? rules.Decade : null,
        AddedSince = rules?.Days is > 0 and <= MaxDays ? DateTime.UtcNow.AddDays(-rules.Days.Value) : null,
        UnreadOnly = rules?.UnwatchedOnly == true,
        Sort = list.SortBy,
        Limit = list.MaxItems
    };

    private static List<ReadingShelfKind> ShownKinds(List<string>? wanted, SmartListViewer viewer) =>
        (wanted is { Count: > 0 }
            ? Enum.GetValues<ReadingShelfKind>().Where(kind => wanted.Contains(kind.ToString()))
            : [ReadingShelfKind.Book, ReadingShelfKind.Audiobook, ReadingShelfKind.ComicSeries])
        .Where(kind => AccessFor(kind, viewer) != null)
        .ToList();

    private static MediaAccessFilter? AccessFor(ReadingShelfKind kind, SmartListViewer viewer) => kind switch
    {
        ReadingShelfKind.Book => viewer.EbookAccess,
        ReadingShelfKind.Audiobook => viewer.AudiobookAccess,
        _ => viewer.ComicAccess
    };

    private async Task<List<SmartListEntryVM>> ResolveShelfAsync(ReadingShelfQuery query, SmartListViewer viewer) =>
        ReadingAccess(viewer) is { } access
            ? await EntriesAsync(await readingShelf.PickAsync(query, viewer.ProfileId, access), viewer.ProfileId, access)
            : [];

    private async Task<List<SmartListEntryVM>> ResolveNextInSeriesAsync(ReadingShelfQuery query, SmartListViewer viewer)
    {
        if (viewer.ProfileId is not { } profileId || ReadingAccess(viewer) is not { } access)
        {
            return [];
        }

        var books = await EntriesAsync(await readingShelf.NextBooksAsync(query, profileId, access), profileId, access);
        if (!query.Kinds.Contains(ReadingShelfKind.ComicSeries) && !query.Kinds.Contains(ReadingShelfKind.ComicIssue))
        {
            return books;
        }

        var issues = await comics.GetContinueReadingAsync(profileId, access, ReadingShelfQuery.LargestRow);
        return books
            .Concat(issues
                .Where(c => c.Kind == ComicUpNextKind.Next && !query.ExcludedLibraryIds.Contains(c.Issue.LibraryId) && (query.LibraryIds.Count == 0 || query.LibraryIds.Contains(c.Issue.LibraryId)))
                .Select(c => Entry(c.Issue)))
            .Take(query.Limit)
            .ToList();
    }

    private static MediaAccessFilter? ReadingAccess(SmartListViewer viewer) =>
        viewer.EbookAccess ?? viewer.AudiobookAccess ?? viewer.ComicAccess;

    private async Task<List<SmartListEntryVM>> EntriesAsync(List<ReadingShelfPick> picks, Guid? profileId, MediaAccessFilter access)
    {
        var bookIds = Ids(ReadingShelfKind.Book, ReadingShelfKind.Audiobook);
        var seriesIds = Ids(ReadingShelfKind.ComicSeries);
        var issueIds = Ids(ReadingShelfKind.ComicIssue);

        var entries = new Dictionary<Guid, SmartListEntryVM>();
        if (bookIds.Count > 0) foreach (var book in await books.GetItemsAsync(bookIds, profileId, access)) entries[book.Id] = Entry(book);
        if (seriesIds.Count > 0) foreach (var series in await comics.GetSeriesItemsAsync(seriesIds, profileId, access)) entries[series.Id] = Entry(series);
        if (issueIds.Count > 0) foreach (var issue in await comics.GetIssueItemsAsync(issueIds, profileId, access)) entries[issue.Id] = Entry(issue);

        return picks.Where(p => entries.ContainsKey(p.Id)).Select(p => entries[p.Id]).ToList();

        List<Guid> Ids(params ReadingShelfKind[] kinds) => picks.Where(p => kinds.Contains(p.Kind)).Select(p => p.Id).ToList();
    }

    private static SmartListEntryVM Entry(BookListItemVM book) => new()
    {
        Kind = SmartListEntryKind.Book,
        Id = book.Id,
        Title = book.Title,
        Subtitle = book.Authors,
        ImageUrl = book.CoverUrl,
        Book = book
    };

    private static SmartListEntryVM Entry(ComicSeriesListItemVM series) => new()
    {
        Kind = SmartListEntryKind.ComicSeries,
        Id = series.Id,
        Title = series.Title,
        Subtitle = series.Publisher,
        ImageUrl = series.CoverUrl,
        ComicSeries = series
    };

    private static SmartListEntryVM Entry(ComicIssueListItemVM issue) => new()
    {
        Kind = SmartListEntryKind.ComicIssue,
        Id = issue.Id,
        Title = issue.Title,
        Subtitle = issue.StoryTitle,
        ImageUrl = issue.CoverUrl,
        ComicIssue = issue
    };

    private async Task<List<SmartListEntryVM>> ResolveContinueReadingAsync(SmartList list, SmartListViewer viewer)
    {
        if (viewer.ProfileId is not { } profileId)
        {
            return [];
        }

        var limit = Math.Clamp(list.MaxItems, 1, 50);
        var ebooks = viewer.EbookAccess is { } ebookAccess ? await books.GetUnreadAsync(profileId, ebookAccess, limit) : [];
        var issues = viewer.ComicAccess is { } comicAccess ? await comics.GetContinueReadingAsync(profileId, comicAccess, limit) : [];

        return ebooks
            .Select(book => (book.LastReadAt, Entry: new SmartListEntryVM
            {
                Kind = SmartListEntryKind.Ebook,
                Id = book.Id,
                Title = book.Title,
                Subtitle = book.Authors,
                ImageUrl = book.CoverUrl,
                Ebook = book
            }))
            .Concat(issues.Select(comic => (comic.LastReadAt, Entry: new SmartListEntryVM
            {
                Kind = SmartListEntryKind.Comic,
                Id = comic.Issue.Id,
                Title = comic.Issue.Title,
                Subtitle = comic.Issue.StoryTitle,
                ImageUrl = comic.Issue.CoverUrl,
                Comic = comic
            })))
            .OrderByDescending(row => row.LastReadAt)
            .Take(limit)
            .Select(row => row.Entry)
            .ToList();
    }

    private async Task<List<SmartListEntryVM>> ResolveContinueListeningAsync(SmartList list, SmartListViewer viewer)
    {
        if (viewer.ProfileId is not { } profileId)
        {
            return [];
        }

        var access = new PlaylistAccessFilter
        {
            HasAllLibraryAccess = viewer.HasAllLibraryAccess,
            AllowedLibraryIds = viewer.AllowedLibraryIds,
            AllowedMovieRatings = viewer.AllowedMovieRatings,
            AllowedTvRatings = viewer.AllowedTvRatings,
            AllowedMusicRatings = viewer.MusicAccess.AllowedRatings,
            BlockUnratedContent = viewer.BlockUnrated
        };

        return await continueListening.GetEntriesAsync(profileId, access, list.MaxItems, audiobooks: viewer.AudiobookAccess);
    }

    private async Task<List<SmartListEntryVM>> ResolveRecordingsAsync(SmartList list, SmartListRulesDto? rules, SmartListViewer viewer)
    {
        if (viewer.ProfileId is not { } profileId)
        {
            return [];
        }

        if (!await LiveTvPermissions.CanRecordAsync(iptvRepository, profileId))
        {
            return [];
        }

        DateTime? since = rules?.Days is > 0 ? DateTime.UtcNow.AddDays(-rules.Days.Value) : null;
        var sessions = await iptvRepository.GetSessionsForProfileAsync(profileId);

        return sessions
            .Where(s => s.Status == IptvRecordingSessionStatus.Completed && !string.IsNullOrWhiteSpace(s.OutputFilePath))
            .Where(s => since == null || s.StartTime >= since)
            .OrderByDescending(s => s.StartTime)
            .Take(list.MaxItems)
            .Select(s =>
            {
                var recording = IptvRecordingSessionVM.FromEntity(s);
                return new SmartListEntryVM
                {
                    Kind = SmartListEntryKind.Recording,
                    Id = s.Id,
                    Title = s.Title,
                    Subtitle = string.IsNullOrWhiteSpace(s.EpisodeTitle) ? recording.Schedule.Channel.Name : s.EpisodeTitle,
                    ImageUrl = recording.Schedule.Channel.LogoUrl,
                    Recording = recording
                };
            })
            .ToList();
    }
}
