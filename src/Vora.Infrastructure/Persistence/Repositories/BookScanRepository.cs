using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Books.Scanning;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class BookScanRepository(VoraDbContext context, IMediaRepository media, ReferenceWriteGate gate) : IBookScanRepository
{
    private const int LongestTitle = BookReferences.LongestTitle;
    private const MediaCastRole ScannedRoles = MediaCastRole.Author | MediaCastRole.Narrator;

    private readonly BookReferences _references = new(context);

    public Task<List<KnownBookFile>> GetKnownFilesAsync(Guid libraryId) =>
        context.Books
            .AsNoTracking()
            .Where(b => b.LibraryId == libraryId)
            .SelectMany(b => b.MediaParts.Select(p => new KnownBookFile(b.Id, p.FilePath, p.FileSizeBytes, p.LastAnalyzedAt)))
            .ToListAsync();

    public Task<List<Guid>> GetLibrariesReadBeforeAsync(DateTime moment, CancellationToken cancellationToken = default) =>
        context.Books
            .AsNoTracking()
            .Where(b => b.MissingSince == null && b.MediaParts.Any(p => p.LastAnalyzedAt < moment))
            .Select(b => b.LibraryId)
            .Distinct()
            .ToListAsync(cancellationToken);

    public Task<List<Guid>> GetLibrariesAsync(CancellationToken cancellationToken = default) =>
        context.MediaLibraries.Where(l => l.Type == LibraryType.Audiobook || l.Type == LibraryType.EBook).Select(l => l.Id).ToListAsync(cancellationToken);

    public Task<SavedBook> SaveAsync(AudiobookScanRecord record, CancellationToken cancellationToken = default) =>
        SaveThroughGateAsync(() => SaveWithinGateAsync(record, cancellationToken), record.FolderPath, cancellationToken);

    public Task<SavedBook> SaveAsync(EbookScanRecord record, CancellationToken cancellationToken = default) =>
        SaveThroughGateAsync(() => SaveWithinGateAsync(record, cancellationToken), record.FilePath, cancellationToken);

    public Task<List<UnreadableBookFile>> GetUnreadableFilesAsync(Guid libraryId, CancellationToken cancellationToken = default) =>
        context.UnreadableLibraryFiles
            .AsNoTracking()
            .Where(f => f.LibraryId == libraryId)
            .OrderBy(f => f.FilePath)
            .Select(f => new UnreadableBookFile(f.FilePath, f.SizeBytes, f.ModifiedAt, f.Reason, f.FoundAt))
            .ToListAsync(cancellationToken);

    public async Task SaveUnreadableFileAsync(Guid libraryId, UnreadableBookFile file, CancellationToken cancellationToken = default)
    {
        var known = await context.UnreadableLibraryFiles.FirstOrDefaultAsync(f => f.LibraryId == libraryId && f.FilePath == file.FilePath, cancellationToken);
        if (known == null)
        {
            known = new UnreadableLibraryFile { LibraryId = libraryId, FilePath = file.FilePath, Reason = file.Reason };
            context.UnreadableLibraryFiles.Add(known);
        }
        known.SizeBytes = file.SizeBytes;
        known.ModifiedAt = file.ModifiedAt;
        known.Reason = BookReferences.Limit(file.Reason, LongestTitle);
        known.FoundAt = file.FoundAt;
        await context.SaveChangesAsync(cancellationToken);
    }

    public Task ForgetUnreadableFilesAsync(Guid libraryId, IReadOnlyCollection<string> filePaths, CancellationToken cancellationToken = default) =>
        context.UnreadableLibraryFiles.Where(f => f.LibraryId == libraryId && filePaths.Contains(f.FilePath)).ExecuteDeleteAsync(cancellationToken);

    private async Task<SavedBook> SaveThroughGateAsync(Func<Task<SavedBook>> save, string path, CancellationToken cancellationToken)
    {
        SavedBook? saved = null;
        await gate.RunAsync(async () =>
        {
            context.ChangeTracker.Clear();
            try
            {
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                saved = await save();
                await transaction.CommitAsync(cancellationToken);
            }
            finally
            {
                context.ChangeTracker.Clear();
            }
        });
        return saved ?? throw new InvalidOperationException($"The book in {path} was not saved.");
    }

    private async Task<SavedBook> SaveWithinGateAsync(AudiobookScanRecord record, CancellationToken cancellationToken)
    {
        var work = await _references.EnsureWorkAsync(record.Identity.Title, record.Identity.Authors.FirstOrDefault(), null, cancellationToken);
        var existing = await FindAsync(record, work, cancellationToken);
        var book = existing ?? new Book { Title = record.Identity.Title, LibraryId = record.LibraryId, Format = BookFormat.Audiobook };

        await ApplyAsync(book, record, work, cancellationToken);
        book.GenreNames ??= [];
        book.IsAbridged = record.Identity.IsAbridged;
        book.LengthSeconds = record.Files.Sum(f => f.Facts.DurationSeconds);
        await ApplyPeopleAsync(book, record.Identity, cancellationToken);
        await ApplyFilesAsync(book, record, cancellationToken);
        await StoreAsync(book, existing == null, cancellationToken);
        await ReplaceChaptersAsync(book.Id, book.LengthSeconds ?? 0, record.Chapters, cancellationToken);
        await _references.ShareSeriesAsync(book.WorkId ?? work.Id, cancellationToken);
        return new SavedBook(book.Id, existing == null);
    }

    private async Task<SavedBook> SaveWithinGateAsync(EbookScanRecord record, CancellationToken cancellationToken)
    {
        var work = await _references.EnsureWorkAsync(record.Identity.Title, record.Identity.Authors.FirstOrDefault(), null, cancellationToken);
        var existing = await FindAsync(record, work, cancellationToken);
        var book = existing ?? new Book { Title = record.Identity.Title, LibraryId = record.LibraryId, Format = BookFormat.EBook };

        var part = book.MediaParts.FirstOrDefault(p => p.FilePath == record.FilePath);
        if (part == null)
        {
            part = new MediaPart { FilePath = record.FilePath, MediaItemId = book.Id };
            if (existing != null) context.MediaParts.Add(part);
            else book.MediaParts.Add(part);
        }
        part.Container = record.Container;
        part.FileSizeBytes = record.SizeBytes;
        part.LastAnalyzedAt = DateTime.UtcNow;
        part.PartNumber = EbookFormats.Order(record.Container, record.IsProtected);

        if (book.MediaParts.All(p => p == part || p.PartNumber >= part.PartNumber || !File.Exists(p.FilePath)))
        {
            await ApplyAsync(book, record, work, cancellationToken);
            await ApplyPeopleAsync(book, record.Identity, cancellationToken);
            book.IsProtected = record.IsProtected;
        }
        book.MissingSince = null;
        book.GenreNames ??= [];

        await StoreAsync(book, existing == null, cancellationToken);
        await _references.ShareSeriesAsync(book.WorkId ?? work.Id, cancellationToken);
        return new SavedBook(book.Id, existing == null);
    }

    private async Task StoreAsync(Book book, bool isNew, CancellationToken cancellationToken)
    {
        if (isNew) await media.AddMediaItemAsync(book);
        else await context.SaveChangesAsync(cancellationToken);
    }

    private async Task<Book?> FindAsync(EbookScanRecord record, BookWork work, CancellationToken cancellationToken)
    {
        var owner = await context.Books
            .Where(b => b.LibraryId == record.LibraryId && b.MediaParts.Any(p => p.FilePath == record.FilePath))
            .OrderBy(b => b.AddedAt)
            .Select(b => (Guid?)b.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (owner is { } ownerId) return await LoadAsync(ownerId, cancellationToken);

        var isbn = record.Identity.Isbn;
        var candidates = await context.Books
            .AsNoTracking()
            .Where(b => b.LibraryId == record.LibraryId && b.Format == BookFormat.EBook && (b.WorkId == work.Id || (isbn != null && b.Isbn == isbn)))
            .OrderBy(b => b.AddedAt)
            .Select(b => new { b.Id, b.WorkId, b.Language, Files = b.MediaParts.Select(p => new { p.FilePath, p.Container }).ToList() })
            .ToListAsync(cancellationToken);

        var language = BookReferences.Limited(record.Language, 16);
        foreach (var candidate in candidates.Where(c => language == null || c.Language == null || c.Language == language))
        {
            var present = candidate.Files.Where(f => File.Exists(f.FilePath)).ToList();
            var moved = present.Count == 0;
            var anotherFormat = present.All(f => f.Container != record.Container)
                && present.Any(f => string.Equals(Path.GetDirectoryName(f.FilePath), record.FolderPath, StringComparison.Ordinal));
            if (moved || anotherFormat) return await LoadAsync(candidate.Id, cancellationToken);
        }
        return null;
    }

    private async Task<Book?> FindAsync(AudiobookScanRecord record, BookWork work, CancellationToken cancellationToken)
    {
        var paths = record.Files.Select(f => f.Path).ToList();
        var owners = await context.Books
            .Where(b => b.LibraryId == record.LibraryId && b.MediaParts.Any(p => paths.Contains(p.FilePath)))
            .Select(b => new { b.Id, Shared = b.MediaParts.Count(p => paths.Contains(p.FilePath)), b.AddedAt })
            .OrderByDescending(b => b.Shared)
            .ThenBy(b => b.AddedAt)
            .ToListAsync(cancellationToken);
        if (owners.Count > 0) return await LoadAsync(owners[0].Id, cancellationToken);

        var asin = record.Identity.Asin;
        var narrators = BookNames.Key(string.Concat(record.Identity.Narrators));
        var candidates = await context.Books
            .AsNoTracking()
            .Where(b => b.LibraryId == record.LibraryId && b.Format == BookFormat.Audiobook && (b.WorkId == work.Id || (asin != null && b.Asin == asin)))
            .OrderBy(b => b.AddedAt)
            .Select(b => new { b.Id, b.Asin, b.Narrators, Files = b.MediaParts.Select(p => p.FilePath).ToList() })
            .ToListAsync(cancellationToken);

        var moved = candidates.FirstOrDefault(b =>
            b.Files.All(file => !File.Exists(file))
            && (asin != null && b.Asin != null ? b.Asin == asin : BookNames.Key(b.Narrators) == narrators));
        return moved == null ? null : await LoadAsync(moved.Id, cancellationToken);
    }

    private Task<Book?> LoadAsync(Guid id, CancellationToken cancellationToken) =>
        context.Books
            .AsSplitQuery()
            .Include(b => b.MediaParts).ThenInclude(p => p.AudioTracks)
            .Include(b => b.Cast).ThenInclude(c => c.Actor)
            .FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

    private async Task ApplyAsync(Book book, BookScanRecord record, BookWork work, CancellationToken cancellationToken)
    {
        var identity = record.Identity;
        var hasCatalogGenres = await TakeBackFromCatalogsAsync(book, record, cancellationToken);
        if (!book.IsLocked(nameof(Book.Title)))
        {
            book.Title = BookReferences.Limit(identity.Title, LongestTitle);
            if (!book.IsLocked(nameof(Book.SortTitle))) book.SortTitle = BookNames.SortTitle(book.Title);
        }
        if (!book.IsLocked(nameof(Book.Subtitle))) book.Subtitle = BookReferences.Limited(identity.Subtitle, LongestTitle) ?? book.Subtitle;
        if (!book.IsLocked(nameof(Book.Overview))) book.Overview = record.Overview ?? (await IsSuppliedAsync(book, BookDetail.Overview, cancellationToken) ? book.Overview : null);
        if (!book.IsLocked(nameof(Book.ReleaseDate)) && identity.Year is > 0 and < 3000 and { } year && book.ReleaseDate?.Year != year) book.ReleaseDate = new DateOnly(year, 1, 1);
        if (!book.IsLocked(nameof(Book.Publisher))) book.Publisher = BookReferences.Limited(record.Publisher, 256) ?? book.Publisher;
        if (!book.IsLocked(nameof(Book.Language))) book.Language = BookReferences.Limited(record.Language, 16) ?? book.Language;
        if (!book.IsLocked(nameof(Book.GenreNames)) && !hasCatalogGenres && record.Genres.Count > 0) book.GenreNames = record.Genres.ToList();
        if (!book.IsLocked(nameof(Book.PosterUrl)) && record.CoverUrl != null)
        {
            book.PosterUrl = record.CoverUrl;
            book.OriginalPosterUrl = record.CoverUrl;
        }
        if (!book.IsLocked(nameof(Book.Series)))
        {
            await ApplySeriesAsync(book, book.WorkId ?? work.Id, identity, cancellationToken);
        }

        book.Asin = identity.Asin ?? book.Asin;
        book.Isbn = identity.Isbn ?? book.Isbn;
        book.FolderPath = BookReferences.Limited(record.FolderPath, 1024);
        book.MissingSince = null;
        if (book.WorkId == null || book.WorkLinkSource is BookWorkLinkSource.None or BookWorkLinkSource.TitleAndAuthor)
        {
            book.WorkId = work.Id;
            book.WorkLinkSource = BookWorkLinkSource.TitleAndAuthor;
        }
    }

    private async Task ApplySeriesAsync(Book book, Guid workId, BookIdentity identity, CancellationToken cancellationToken)
    {
        if (identity.Series != null)
        {
            var series = await _references.EnsureSeriesAsync(identity.Series, identity.Authors.FirstOrDefault(), cancellationToken);
            var position = identity.SeriesPosition is { } read ? await _references.NumberInAsync(series, book, workId, identity.Series, Math.Round(read, 2), cancellationToken) : book.SeriesId == series.Id ? book.SeriesPosition : null;
            (book.SeriesId, book.SeriesPosition, book.IsSeriesFromFile) = (series.Id, position, true);
            return;
        }

        book.IsSeriesFromFile = false;
        if (book.SeriesId == null || await IsSuppliedAsync(book, BookDetail.Series, cancellationToken)) return;

        (book.SeriesId, book.SeriesPosition) = (null, null);
        foreach (var link in await context.CatalogLinks.Where(l => l.MediaItemId == book.Id && l.ExternalId != null).ToListAsync(cancellationToken)) link.CheckedAt = CatalogTimes.AskNow;
    }

    private async Task ApplyPeopleAsync(Book book, BookIdentity identity, CancellationToken cancellationToken)
    {
        if (book.IsLocked(nameof(Book.Cast))) return;

        var replaced = ScannedRoles;
        if (identity.Authors.Count == 0 && await IsSuppliedAsync(book, BookDetail.Authors, cancellationToken)) replaced &= ~MediaCastRole.Author;
        if (identity.Narrators.Count == 0 && await IsSuppliedAsync(book, BookDetail.Narrators, cancellationToken)) replaced &= ~MediaCastRole.Narrator;
        await _references.SetPeopleAsync(book, identity.Authors, identity.Narrators, replaced, cancellationToken);
    }

    private Task<bool> IsSuppliedAsync(Book book, string detail, CancellationToken cancellationToken) =>
        context.CatalogLinks.AnyAsync(l => l.MediaItemId == book.Id && l.Supplied.Contains(detail), cancellationToken);

    private async Task<bool> TakeBackFromCatalogsAsync(Book book, BookScanRecord record, CancellationToken cancellationToken)
    {
        var identity = record.Identity;
        string?[] own =
        [
            identity.Subtitle == null ? null : BookDetail.Subtitle,
            record.Overview == null ? null : BookDetail.Overview,
            identity.Year == null ? null : BookDetail.ReleaseDate,
            record.Publisher == null ? null : BookDetail.Publisher,
            record.Language == null ? null : BookDetail.Language,
            record.CoverUrl == null ? null : BookDetail.Cover,
            identity.Series == null ? null : BookDetail.Series,
            identity.Authors.Count == 0 ? null : BookDetail.Authors,
            identity.Narrators.Count == 0 ? null : BookDetail.Narrators
        ];
        var links = await context.CatalogLinks.Where(l => l.MediaItemId == book.Id).ToListAsync(cancellationToken);
        if (!book.IsLocked(nameof(Book.Title)) && BookNames.TitleKey(book.Title) != BookNames.TitleKey(identity.Title)) book.WorkIds = null;
        var isAnotherBook = links.Count > 0 && !book.IsLocked(nameof(Book.Title)) && BookNames.TitleKey(book.Title) != BookNames.TitleKey(identity.Title);
        if (isAnotherBook)
        {
            foreach (var detail in links.SelectMany(l => l.Supplied).Distinct().ToList()) await _references.ClearAsync(book, detail, cancellationToken);
            if (book.WorkLinkSource == BookWorkLinkSource.Provider) book.WorkLinkSource = BookWorkLinkSource.None;
        }
        foreach (var link in links)
        {
            if (isAnotherBook || link.ExternalId == null) context.CatalogLinks.Remove(link);
            else link.Supplied = link.Supplied.Where(detail => !own.Contains(detail)).ToList();
        }
        return !isAnotherBook && links.Exists(l => l.Supplied.Contains(BookDetail.Genres));
    }

    private async Task ApplyFilesAsync(Book book, AudiobookScanRecord record, CancellationToken cancellationToken)
    {
        var paths = record.Files.Select(f => f.Path).ToList();
        var elsewhere = await context.MediaParts
            .Include(p => p.AudioTracks)
            .Where(p => paths.Contains(p.FilePath) && context.Books.Any(b => b.Id == p.MediaItemId && b.Id != book.Id && b.LibraryId == record.LibraryId))
            .ToListAsync(cancellationToken);
        var losing = elsewhere.Select(p => p.MediaItemId).OfType<Guid>().Distinct().ToList();

        var known = book.MediaParts.Concat(elsewhere).GroupBy(p => p.FilePath, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var part in book.MediaParts.Where(p => !paths.Contains(p.FilePath)).ToList()) context.MediaParts.Remove(part);

        var analyzedAt = DateTime.UtcNow;
        for (var i = 0; i < record.Files.Count; i++)
        {
            var file = record.Files[i];
            if (!known.TryGetValue(file.Path, out var part))
            {
                part = new MediaPart { FilePath = file.Path, MediaItemId = book.Id };
                context.MediaParts.Add(part);
            }
            part.MediaItemId = book.Id;
            part.PartNumber = i + 1;
            part.Container = Path.GetExtension(file.Path).TrimStart('.').ToLowerInvariant();
            part.FileSizeBytes = file.SizeBytes;
            part.OverallBitrate = file.Facts.BitrateBps;
            part.Duration = TimeSpan.FromSeconds(file.Facts.DurationSeconds);
            part.LastAnalyzedAt = analyzedAt;

            var track = part.AudioTracks.FirstOrDefault();
            if (track == null)
            {
                track = new MediaAudioTrack { MediaPartId = part.Id, IsDefault = true };
                context.Add(track);
            }
            track.Codec = file.Facts.Codec;
            track.Channels = file.Facts.Channels;
        }

        foreach (var loser in await context.Books.Where(b => losing.Contains(b.Id)).Include(b => b.MediaParts).ToListAsync(cancellationToken))
        {
            if (loser.MediaParts.All(p => paths.Contains(p.FilePath))) loser.MissingSince ??= analyzedAt;
        }
    }

    private async Task ReplaceChaptersAsync(Guid bookId, double lengthSeconds, IReadOnlyList<TimelineChapter> chapters, CancellationToken cancellationToken)
    {
        var known = await context.MediaChapters.Where(c => c.MediaItemId == bookId).ToListAsync(cancellationToken);
        var sameLength = known.Count > 1 && known.TrueForAll(c => c.Source == ChapterSource.Provider) && Math.Abs(known.Max(c => c.EndSeconds) - lengthSeconds) < 1;
        if (chapters.Count <= 1 && sameLength) return;

        context.MediaChapters.RemoveRange(known);
        context.MediaChapters.AddRange(chapters.Select((c, i) => new MediaItemChapter
        {
            MediaItemId = bookId,
            Position = i,
            Title = c.Title,
            StartSeconds = c.StartSeconds,
            EndSeconds = c.EndSeconds,
            Source = c.Source
        }));
        await context.SaveChangesAsync(cancellationToken);
    }
}
