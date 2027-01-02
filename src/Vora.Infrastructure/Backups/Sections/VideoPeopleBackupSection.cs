using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Vora.Application.Backups;
using Vora.Application.Settings;
using Vora.Application.VideoPeople;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;

namespace Vora.Infrastructure.Backups.Sections;

public sealed class VideoPersonRecord
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public DateOnly? Birthday { get; set; }
    public string? Note { get; set; }
    public DateTime AddedAt { get; set; }
    public List<TaggedVideoRecord> Videos { get; set; } = [];
}

public sealed class TaggedVideoRecord
{
    public Guid Id { get; set; }
    public List<string> FilePaths { get; set; } = [];
}

public sealed class VideoPeopleBackupSection(VoraDbContext db, IOptions<StoragePathsOptions> storagePaths) : IBackupSection
{
    private static readonly BackupRowNoun TagNoun = new("tagged video", "tagged videos");

    public string Key => "library.video-people";
    public string DisplayName => "People in Other Videos";
    public BackupSectionGroup Group => BackupSectionGroup.Library;
    public bool RequiresExplicitConfirm => false;
    public bool CanGrowLarge => false;
    public string? DestructiveWarning => "Replaces the people in your Other Videos libraries and who is tagged in which video. Photos are not in the backup; the ones already on this server are kept.";

    public async Task WriteAsync(IBackupWriter writer, CancellationToken ct)
    {
        var people = await db.VideoPeople.AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct);
        var tags = (await db.VideoPersonTags.AsNoTracking().ToListAsync(ct)).ToLookup(t => t.PersonId, t => t.MediaItemId);
        var files = (await db.MediaParts
                .AsNoTracking()
                .Where(p => db.VideoPersonTags.Any(t => t.MediaItemId == p.MediaItemId))
                .Select(p => new { p.MediaItemId, p.FilePath })
                .ToListAsync(ct))
            .ToLookup(p => p.MediaItemId, p => p.FilePath);

        await writer.WriteJsonAsync($"{Key}/people.json", people.Select(p => new VideoPersonRecord
        {
            Id = p.Id,
            Name = p.Name,
            PhotoUrl = p.PhotoUrl,
            Birthday = p.Birthday,
            Note = p.Note,
            AddedAt = p.AddedAt,
            Videos = tags[p.Id].Select(id => new TaggedVideoRecord { Id = id, FilePaths = files[id].ToList() }).ToList()
        }).ToList(), ct);
    }

    public async Task<BackupSectionImportResult> ReadAsync(IBackupReader reader, CancellationToken ct)
    {
        var records = await reader.ReadJsonAsync<List<VideoPersonRecord>>($"{Key}/people.json", ct);
        if (records == null) return new BackupSectionImportResult();

        foreach (var video in records.SelectMany(r => r.Videos)) video.FilePaths = video.FilePaths.Select(reader.Paths.MapOrNull).OfType<string>().ToList();
        var locate = await VideosAsync(records, ct);

        var former = await db.VideoPeople.ToListAsync(ct);
        var photoById = former.ToDictionary(p => p.Id, p => p.PhotoUrl);
        var photoByName = former.ToDictionary(p => p.NameKey, p => p.PhotoUrl);
        db.RemoveRange(former);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var tally = new BackupSkipTally();
        var restored = records
            .Where(r => VideoPersonName.Clean(r.Name).Length is > 0 and <= VideoPersonName.MaxLength)
            .DistinctBy(r => r.Id)
            .DistinctBy(r => VideoPersonName.KeyOf(r.Name))
            .ToList();
        foreach (var record in restored)
        {
            var key = VideoPersonName.KeyOf(record.Name);
            var videos = record.Videos.Select(locate).ToList();
            tally.Skip(TagNoun, BackupSkipReason.MissingItem, videos.Count(id => id == null));
            db.VideoPeople.Add(new VideoPerson
            {
                Id = record.Id,
                Name = VideoPersonName.Clean(record.Name),
                NameKey = key,
                PhotoUrl = photoById.GetValueOrDefault(record.Id) ?? photoByName.GetValueOrDefault(key) ?? Present(record.PhotoUrl),
                Birthday = record.Birthday,
                Note = record.Note,
                AddedAt = record.AddedAt,
                Tags = videos.OfType<Guid>().Distinct().Select(id => new VideoPersonTag { PersonId = record.Id, MediaItemId = id }).ToList()
            });
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        return tally.ToResult(restored.Count);
    }

    private async Task<Func<TaggedVideoRecord, Guid?>> VideosAsync(List<VideoPersonRecord> records, CancellationToken ct)
    {
        var tagged = records.SelectMany(r => r.Videos).ToList();
        var paths = tagged.SelectMany(v => v.FilePaths).Distinct().ToList();
        var ids = tagged.Select(v => v.Id).Distinct().ToList();
        var videos = db.MediaItems.AsNoTracking().Where(m => m is Movie && m.Library.Type == LibraryType.HomeVideo);

        var byFile = (await db.MediaParts
                .AsNoTracking()
                .Where(p => paths.Contains(p.FilePath) && videos.Any(m => m.Id == p.MediaItemId))
                .Select(p => new { p.FilePath, p.MediaItemId })
                .ToListAsync(ct))
            .GroupBy(p => p.FilePath, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().MediaItemId, StringComparer.Ordinal);
        var present = await videos.Where(m => ids.Contains(m.Id)).Select(m => m.Id).ToHashSetAsync(ct);

        return video => video.FilePaths.Select(path => byFile.GetValueOrDefault(path)).FirstOrDefault(id => id != null)
            ?? (present.Contains(video.Id) ? video.Id : null);
    }

    private string? Present(string? photoUrl) =>
        VideoPersonPhotoStore.PathOf(StorageRoots.CustomArtwork(storagePaths.Value), photoUrl) is { } path && File.Exists(path) ? photoUrl : null;
}
