using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.Scanning;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class BookScanRepository(VoraDbContext context, IMediaRepository media, ReferenceWriteGate gate) : IBookScanRepository
{
    private const int LongestTitle = 500;
    private const int LongestPeople = 1000;
    private const MediaCastRole ScannedRoles = MediaCastRole.Author | MediaCastRole.Narrator;

    public Task<List<KnownBookFile>> GetKnownFilesAsync(Guid libraryId) =>
        context.Books
            .AsNoTracking()
            .Where(b => b.LibraryId == libraryId)
            .SelectMany(b => b.MediaParts.Select(p => new KnownBookFile(b.Id, p.FilePath, p.FileSizeBytes, p.LastAnalyzedAt)))
            .ToListAsync();

    public Task<SavedBook> SaveAsync(AudiobookScanRecord record, CancellationToken cancellationToken = default) =>
        SaveThroughGateAsync(() => SaveWithinGateAsync(record, cancellationToken), record.FolderPath);

    public Task<SavedBook> SaveAsync(EbookScanRecord record, CancellationToken cancellationToken = default) =>
        SaveThroughGateAsync(() => SaveWithinGateAsync(record, cancellationToken), record.FilePath);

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
        known.Reason = Limit(file.Reason, LongestTitle);
        known.FoundAt = file.FoundAt;
        await context.SaveChangesAsync(cancellationToken);
    }

    public Task ForgetUnreadableFilesAsync(Guid libraryId, IReadOnlyCollection<string> filePaths, CancellationToken cancellationToken = default) =>
        context.UnreadableLibraryFiles.Where(f => f.LibraryId == libraryId && filePaths.Contains(f.FilePath)).ExecuteDeleteAsync(cancellationToken);

    private async Task<SavedBook> SaveThroughGateAsync(Func<Task<SavedBook>> save, string path)
    {
        SavedBook? saved = null;
        await gate.RunAsync(async () =>
        {
            context.ChangeTracker.Clear();
            try
            {
                saved = await save();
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
        var work = await EnsureWorkAsync(record.Identity, cancellationToken);
        var existing = await FindAsync(record, work, cancellationToken);
        var book = existing ?? new Book { Title = record.Identity.Title, LibraryId = record.LibraryId, Format = BookFormat.Audiobook };

        await ApplyAsync(book, record, work, cancellationToken);
        book.IsAbridged = record.Identity.IsAbridged;
        book.LengthSeconds = record.Files.Sum(f => f.Facts.DurationSeconds);
        await ApplyPeopleAsync(book, record.Identity, cancellationToken);
        await ApplyFilesAsync(book, record, cancellationToken);
        await StoreAsync(book, existing == null, cancellationToken);
        await ReplaceChaptersAsync(book.Id, record.Chapters, cancellationToken);
        return new SavedBook(book.Id, existing == null);
    }

    private async Task<SavedBook> SaveWithinGateAsync(EbookScanRecord record, CancellationToken cancellationToken)
    {
        var work = await EnsureWorkAsync(record.Identity, cancellationToken);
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

        await StoreAsync(book, existing == null, cancellationToken);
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

        var language = Limited(record.Language, 16);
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
        if (!book.IsLocked(nameof(Book.Title)))
        {
            book.Title = Limit(identity.Title, LongestTitle);
            if (!book.IsLocked(nameof(Book.SortTitle))) book.SortTitle = BookNames.SortTitle(book.Title);
        }
        if (!book.IsLocked(nameof(Book.Subtitle))) book.Subtitle = Limited(identity.Subtitle, LongestTitle) ?? book.Subtitle;
        if (!book.IsLocked(nameof(Book.Overview))) book.Overview = record.Overview ?? book.Overview;
        if (!book.IsLocked(nameof(Book.ReleaseDate)) && identity.Year is > 0 and < 3000 and { } year && book.ReleaseDate?.Year != year) book.ReleaseDate = new DateOnly(year, 1, 1);
        if (!book.IsLocked(nameof(Book.Publisher))) book.Publisher = Limited(record.Publisher, 256) ?? book.Publisher;
        if (!book.IsLocked(nameof(Book.Language))) book.Language = Limited(record.Language, 16) ?? book.Language;
        if (!book.IsLocked(nameof(Book.PosterUrl)) && record.CoverUrl != null)
        {
            book.PosterUrl = record.CoverUrl;
            book.OriginalPosterUrl = record.CoverUrl;
        }
        if (!book.IsLocked(nameof(Book.Series)))
        {
            if (identity.Series != null) book.SeriesId = (await EnsureSeriesAsync(identity.Series, identity.Authors.FirstOrDefault(), cancellationToken)).Id;
            book.SeriesPosition = identity.SeriesPosition is { } position ? Math.Round(position, 2) : book.SeriesPosition;
        }

        book.Asin = identity.Asin ?? book.Asin;
        book.Isbn = identity.Isbn ?? book.Isbn;
        book.FolderPath = Limited(record.FolderPath, 1024);
        book.MissingSince = null;
        if (book.WorkId == null || book.WorkLinkSource is BookWorkLinkSource.None or BookWorkLinkSource.TitleAndAuthor)
        {
            book.WorkId = work.Id;
            book.WorkLinkSource = BookWorkLinkSource.TitleAndAuthor;
        }
    }

    private async Task ApplyPeopleAsync(Book book, BookIdentity identity, CancellationToken cancellationToken)
    {
        if (book.IsLocked(nameof(Book.Cast))) return;

        var wanted = new Dictionary<Guid, MediaCastMember>();
        var order = 0;
        foreach (var (name, role) in identity.Authors.Select(n => (n, MediaCastRole.Author)).Concat(identity.Narrators.Select(n => (n, MediaCastRole.Narrator))))
        {
            var person = await EnsurePersonAsync(name, cancellationToken);
            if (wanted.TryGetValue(person.Id, out var known)) known.Roles |= role;
            else wanted[person.Id] = new MediaCastMember { ActorId = person.Id, MediaItemId = book.Id, Roles = role, Order = order++ };
        }

        foreach (var member in book.Cast.ToList())
        {
            if (wanted.Remove(member.ActorId, out var match))
            {
                member.Roles = (member.Roles & ~ScannedRoles) | match.Roles;
                member.Order = match.Order;
            }
            else if ((member.Roles & ~ScannedRoles) == 0)
            {
                book.Cast.Remove(member);
            }
            else
            {
                member.Roles &= ~ScannedRoles;
            }
        }
        foreach (var member in wanted.Values) book.Cast.Add(member);

        book.Authors = People(identity.Authors);
        book.Narrators = People(identity.Narrators);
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

    private async Task ReplaceChaptersAsync(Guid bookId, IReadOnlyList<TimelineChapter> chapters, CancellationToken cancellationToken)
    {
        context.MediaChapters.RemoveRange(await context.MediaChapters.Where(c => c.MediaItemId == bookId).ToListAsync(cancellationToken));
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

    private async Task<BookWork> EnsureWorkAsync(BookIdentity identity, CancellationToken cancellationToken)
    {
        var key = BookNames.WorkKey(identity.Title, identity.Authors.FirstOrDefault());
        if (await context.BookWorks.FirstOrDefaultAsync(w => w.MatchKey == key, cancellationToken) is { } known) return known;

        var work = new BookWork { Title = Limit(identity.Title, LongestTitle), MatchKey = key };
        context.BookWorks.Add(work);
        await context.SaveChangesAsync(cancellationToken);
        return work;
    }

    private async Task<BookSeries> EnsureSeriesAsync(string name, string? author, CancellationToken cancellationToken)
    {
        var key = BookNames.SeriesKey(name, author);
        if (await context.BookSeries.FirstOrDefaultAsync(s => s.MatchKey == key, cancellationToken) is { } known) return known;

        var series = new BookSeries { Name = Limit(name, LongestTitle), MatchKey = key };
        context.BookSeries.Add(series);
        await context.SaveChangesAsync(cancellationToken);
        return series;
    }

    private async Task<Actor> EnsurePersonAsync(string name, CancellationToken cancellationToken)
    {
        var lowered = name.ToLowerInvariant();
        var matches = await context.Actors
            .Where(a => a.Name.ToLower() == lowered)
            .Select(a => new { Person = a, WorksOnBooks = a.Roles.Any(r => r.MediaItem is Book) })
            .ToListAsync(cancellationToken);
        var match = matches.Count == 1 ? matches[0] : matches.FirstOrDefault(m => m.WorksOnBooks);
        if (match != null) return match.Person;

        var person = new Actor { Name = name, IsCustom = true };
        context.Actors.Add(person);
        await context.SaveChangesAsync(cancellationToken);
        return person;
    }

    private static string? People(IReadOnlyList<string> names) => names.Count == 0 ? null : Limit(string.Join(", ", names), LongestPeople);

    private static string? Limited(string? text, int length) => text == null ? null : Limit(text, length);

    private static string Limit(string text, int length) => text.Length > length ? text[..length] : text;
}
