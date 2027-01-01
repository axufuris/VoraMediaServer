using Microsoft.EntityFrameworkCore;
using Vora.Application.Media;
using Vora.Application.ReaderApps;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.ReaderApps;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ReaderAppRepository(VoraDbContext context) : IReaderAppRepository
{
    private const string ProfileAccount = nameof(ReaderAppKey.Profile) + "." + nameof(UserProfile.User);
    private const string ProfileSchedules = nameof(ReaderAppKey.Profile) + "." + nameof(UserProfile.AccessSchedules);

    public Task<List<ReaderAppKey>> GetKeysAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        context.ReaderAppKeys.AsNoTracking().Where(k => k.ProfileId == profileId).OrderBy(k => k.CreatedAt).ToListAsync(cancellationToken);

    public Task<ReaderAppKey?> GetKeyByHashAsync(string keyHash, CancellationToken cancellationToken = default) =>
        context.ReaderAppKeys.AsNoTracking()
            .AsSplitQuery()
            .Include(ProfileAccount)
            .Include(ProfileSchedules)
            .OrderBy(k => k.Id)
            .FirstOrDefaultAsync(k => k.KeyHash == keyHash, cancellationToken);

    public async Task AddKeyAsync(ReaderAppKey key, CancellationToken cancellationToken = default)
    {
        context.ReaderAppKeys.Add(key);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> RemoveKeyAsync(Guid profileId, Guid keyId, CancellationToken cancellationToken = default) =>
        await context.ReaderAppKeys.Where(k => k.Id == keyId && k.ProfileId == profileId).ExecuteDeleteAsync(cancellationToken) > 0;

    public Task MarkKeyUsedAsync(Guid keyId, DateTime at, string? from, CancellationToken cancellationToken = default) =>
        context.ReaderAppKeys
            .Where(k => k.Id == keyId)
            .ExecuteUpdateAsync(s => s.SetProperty(k => k.LastUsedAt, at).SetProperty(k => k.LastUsedFrom, from), cancellationToken);

    public async Task<Dictionary<Guid, ReaderAppItem>> GetItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default)
    {
        if (itemIds.Count == 0) return [];
        var items = await context.MediaItems
            .AsNoTracking()
            .Where(m => itemIds.Contains(m.Id))
            .Select(m => new
            {
                m.Id,
                m.Overview,
                Language = m is Book ? ((Book)m).Language : null,
                Publisher = m is Book ? ((Book)m).Publisher : null,
                IsProtected = m is Book && ((Book)m).IsProtected
            })
            .ToListAsync(cancellationToken);
        var files = await context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItemId != null && itemIds.Contains(p.MediaItemId.Value))
            .OrderBy(p => p.PartNumber)
            .Select(p => new { ItemId = p.MediaItemId, p.Id, p.FilePath, p.Container, p.FileSizeBytes })
            .ToListAsync(cancellationToken);
        var filesOf = files.ToLookup(f => f.ItemId, f => new ReaderAppItemFile(f.Id, f.FilePath, f.Container ?? string.Empty, f.FileSizeBytes ?? 0));
        return items.ToDictionary(i => i.Id, i => new ReaderAppItem(i.Id, i.Overview, i.Language, i.Publisher, i.IsProtected ? [] : filesOf[i.Id].ToList()));
    }

    public async Task<ReaderAppItemFiles?> GetFilesAsync(Guid itemId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var item = await Readable(access)
            .Where(m => m.Id == itemId)
            .Select(m => new
            {
                m.Title,
                Files = m.MediaParts.OrderBy(p => p.PartNumber).ThenBy(p => p.Id).Select(p => new { p.Id, p.FilePath, p.Container, p.FileSizeBytes }).ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);
        return item == null
            ? null
            : new ReaderAppItemFiles(item.Title, item.Files.Select(f => new ReaderAppItemFile(f.Id, f.FilePath, f.Container ?? string.Empty, f.FileSizeBytes ?? 0)).ToList());
    }

    public async Task<ReaderAppItemFile?> GetFileAsync(Guid itemId, Guid fileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var file = await Readable(access)
            .Where(m => m.Id == itemId)
            .SelectMany(m => m.MediaParts)
            .Where(p => p.Id == fileId)
            .Select(p => new { p.Id, p.FilePath, p.Container, p.FileSizeBytes })
            .FirstOrDefaultAsync(cancellationToken);
        return file == null ? null : new ReaderAppItemFile(file.Id, file.FilePath, file.Container ?? string.Empty, file.FileSizeBytes ?? 0);
    }

    public async Task<RecognisedFile?> FindByDocumentAsync(string document, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var readable = Readable(access);
        var found = await context.ReaderAppFiles
            .AsNoTracking()
            .Where(f => f.Fingerprint == document || f.NameFingerprint == document)
            .Join(readable, f => f.MediaPart.MediaItemId, m => m.Id, (f, m) => new
            {
                ItemId = m.Id,
                IsComic = m is ComicIssue,
                f.MediaPartId,
                f.MediaPart.FilePath,
                f.MediaPart.Container,
                IsSameFile = f.Fingerprint == document
            })
            .OrderByDescending(f => f.IsSameFile)
            .ThenBy(f => f.MediaPartId)
            .FirstOrDefaultAsync(cancellationToken);
        return found == null ? null : new RecognisedFile(found.ItemId, found.IsComic, found.MediaPartId, found.FilePath, found.Container ?? string.Empty);
    }

    public Task<List<FileToRecognise>> GetFilesToRecogniseAsync(CancellationToken cancellationToken = default) =>
        Readable(MediaAccessFilter.Everything)
            .SelectMany(m => m.MediaParts)
            .Where(p => !context.ReaderAppFiles.Any(f => f.MediaPartId == p.Id && (p.FileSizeBytes == null || f.SizeBytes == p.FileSizeBytes)))
            .OrderBy(p => p.Id)
            .Select(p => new FileToRecognise(p.Id, p.FilePath, p.FileSizeBytes ?? 0))
            .ToListAsync(cancellationToken);

    public async Task SaveFingerprintAsync(ReaderAppFile file, CancellationToken cancellationToken = default) =>
        await context.Database.ExecuteSqlAsync($"""
            INSERT INTO "ReaderAppFiles" ("MediaPartId", "Fingerprint", "NameFingerprint", "SizeBytes")
            SELECT "Id", {file.Fingerprint}, {file.NameFingerprint}, {file.SizeBytes} FROM "MediaParts" WHERE "Id" = {file.MediaPartId}
            ON CONFLICT ("MediaPartId") DO UPDATE SET "Fingerprint" = EXCLUDED."Fingerprint", "NameFingerprint" = EXCLUDED."NameFingerprint", "SizeBytes" = EXCLUDED."SizeBytes"
            """, cancellationToken);

    public Task<ReaderAppPlace?> GetPlaceAsync(Guid profileId, string document, CancellationToken cancellationToken = default) =>
        context.ReaderAppPlaces.AsNoTracking().FirstOrDefaultAsync(p => p.ProfileId == profileId && p.Document == document, cancellationToken);

    public async Task SavePlaceAsync(ReaderAppPlace place, CancellationToken cancellationToken = default) =>
        await context.Database.ExecuteSqlAsync($"""
            INSERT INTO "ReaderAppPlaces" ("Id", "ProfileId", "Document", "Progress", "Percentage", "Device", "DeviceId", "UpdatedAt")
            VALUES ({place.Id}, {place.ProfileId}, {place.Document}, {place.Progress}, {place.Percentage}, {place.Device}, {place.DeviceId}, {place.UpdatedAt})
            ON CONFLICT ("ProfileId", "Document") DO UPDATE SET
                "Progress" = EXCLUDED."Progress", "Percentage" = EXCLUDED."Percentage", "Device" = EXCLUDED."Device",
                "DeviceId" = EXCLUDED."DeviceId", "UpdatedAt" = EXCLUDED."UpdatedAt"
            """, cancellationToken);

    private IQueryable<MediaItem> Readable(MediaAccessFilter access) =>
        context.MediaItems
            .AsNoTracking()
            .Where(MediaAccessRules.Openable(access))
            .Where(m => m is ComicIssue || (m is Book && ((Book)m).Format == BookFormat.EBook && !((Book)m).IsProtected));
}
