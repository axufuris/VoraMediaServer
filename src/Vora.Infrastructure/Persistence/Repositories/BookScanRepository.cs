using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.Scanning;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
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

    public async Task<SavedBook> SaveAsync(AudiobookScanRecord record, CancellationToken cancellationToken = default)
    {
        SavedBook? saved = null;
        await gate.RunAsync(async () =>
        {
            context.ChangeTracker.Clear();
            try
            {
                saved = await SaveWithinGateAsync(record, cancellationToken);
            }
            finally
            {
                context.ChangeTracker.Clear();
            }
        });
        return saved ?? throw new InvalidOperationException($"The audiobook in {record.FolderPath} was not saved.");
    }

    private async Task<SavedBook> SaveWithinGateAsync(AudiobookScanRecord record, CancellationToken cancellationToken)
    {
        var identity = record.Identity;
        var work = await EnsureWorkAsync(identity, cancellationToken);
        var existing = await FindAsync(record, work, cancellationToken);
        var book = existing ?? new Book { Title = identity.Title, LibraryId = record.LibraryId, Format = BookFormat.Audiobook };

        await ApplyAsync(book, record, work, cancellationToken);
        await ApplyPeopleAsync(book, identity, cancellationToken);
        await ApplyFilesAsync(book, record, cancellationToken);

        if (existing == null)
        {
            await media.AddMediaItemAsync(book);
        }
        else
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        await ReplaceChaptersAsync(book.Id, record.Chapters, cancellationToken);
        return new SavedBook(book.Id, existing == null);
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

    private async Task ApplyAsync(Book book, AudiobookScanRecord record, BookWork work, CancellationToken cancellationToken)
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
        book.IsAbridged = identity.IsAbridged;
        book.FolderPath = Limited(record.FolderPath, 1024);
        book.LengthSeconds = record.Files.Sum(f => f.Facts.DurationSeconds);
        book.MissingSince = null;
        if (book.WorkId == null || book.WorkLinkSource is BookWorkLinkSource.None or BookWorkLinkSource.TitleAndAuthor)
        {
            book.WorkId = work.Id;
            book.WorkLinkSource = BookWorkLinkSource.TitleAndAuthor;
        }
    }

    private async Task ApplyPeopleAsync(Book book, AudiobookIdentity identity, CancellationToken cancellationToken)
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

    private async Task<BookWork> EnsureWorkAsync(AudiobookIdentity identity, CancellationToken cancellationToken)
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
