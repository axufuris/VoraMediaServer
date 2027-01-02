using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Vora.Application.Books;
using Vora.Application.Books.Joining;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Books;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class ReadingJoiner(VoraDbContext context, ReferenceWriteGate gate, ILogger<ReadingJoiner> logger) : IReadingJoiner
{
    private const string OpenLibraryPlugin = "openlibrary_books";
    private readonly BookReferences _references = new(context);

    private sealed record Shelved(Guid Id, IReadOnlyList<string> Files);

    private sealed record Credit(Guid BookId, Guid PersonId, string Name, int Order, bool IsSetByHand, bool IsInFilms);

    public async Task<int> JoinAsync(CancellationToken cancellationToken = default)
    {
        var joined = 0;
        await gate.RunAsync(async () =>
        {
            context.ChangeTracker.Clear();
            try
            {
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                var roots = (await context.MediaLibraries.Where(l => l.Type == LibraryType.EBook || l.Type == LibraryType.Audiobook).Select(l => l.FolderPaths).ToListAsync(cancellationToken)).SelectMany(r => r).ToList();
                var files = await FilesAsync(cancellationToken);
                var folders = files.Where(b => b.Files.Count > 0).ToDictionary(b => b.Id, b => BookFolders.Above(b.Files[0], roots));
                joined = await JoinAuthorsAsync(folders, cancellationToken) + await JoinEditionsAsync(files, roots, cancellationToken) + await JoinSeriesAsync(folders, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            finally
            {
                context.ChangeTracker.Clear();
            }
        });
        return joined;
    }

    private async Task<int> JoinAuthorsAsync(Dictionary<Guid, IReadOnlyList<string>> folders, CancellationToken cancellationToken)
    {
        var known = await context.CatalogLinks.AsNoTracking()
            .Where(l => l.MediaItemId != null && l.MediaItem is Book && l.Authors.Count > 0)
            .Select(l => new { BookId = l.MediaItemId, l.ProviderId, l.Authors })
            .ToListAsync(cancellationToken);
        var credits = await CreditsAsync(cancellationToken);
        var byBook = credits.ToLookup(c => c.BookId);
        var catalogIds = new Dictionary<Guid, HashSet<string>>();
        foreach (var link in known)
        {
            var names = byBook[link.BookId.GetValueOrDefault()].ToDictionary(c => c.PersonId, c => c.Name);
            foreach (var (personId, catalogId) in CatalogAuthors.Identify(names, link.Authors))
            {
                if (!catalogIds.TryGetValue(personId, out var ids)) catalogIds[personId] = ids = [];
                ids.Add($"{link.ProviderId}|{catalogId}");
            }
        }

        var authors = credits.GroupBy(c => c.PersonId).Select(person => new JoinableAuthor(person.Key, person.First().Name)
        {
            CatalogIds = catalogIds.GetValueOrDefault(person.Key) ?? [],
            Folders = person.SelectMany(c => folders.GetValueOrDefault(c.BookId) ?? []).Distinct().Where(folder => BookNames.NamesFitTogether(folder, person.First().Name)).Select(BookNames.Key).ToHashSet(),
            IsInFilms = person.First().IsInFilms,
            IsSetByHand = person.Any(c => c.IsSetByHand),
            Books = person.Count()
        }).ToList();
        var otherNames = (await context.PersonNames.AsNoTracking().Select(n => new { n.ActorId, n.MatchKey }).ToListAsync(cancellationToken)).ToLookup(n => n.ActorId, n => n.MatchKey);
        var keptApart = await KeptApartAsync(KeptApartKind.Person, cancellationToken);

        var joins = AuthorJoins.Find(authors, (one, other) => keptApart.Covers([KnownPeople.KeyOf(one.Name), .. otherNames[one.Id]], [KnownPeople.KeyOf(other.Name), .. otherNames[other.Id]]));
        foreach (var join in joins)
        {
            var people = await context.Actors.Where(a => a.Id == join.KeptId || a.Id == join.MergedId).ToDictionaryAsync(a => a.Id, cancellationToken);
            await ReadingNames.MergeAsync(context, people[join.KeptId], people[join.MergedId], cancellationToken);
            context.ChangeTracker.Clear();
            logger.LogInformation("Joined the author {Merged} with {Kept}: one id or one folder, and names that fit together.", people[join.MergedId].Name, people[join.KeptId].Name);
        }
        return joins.Count;
    }

    private async Task<int> JoinEditionsAsync(IReadOnlyList<Shelved> files, List<string> roots, CancellationToken cancellationToken)
    {
        var books = await context.Books.AsNoTracking()
            .Where(b => b.WorkId != null && b.MissingSince == null)
            .OrderBy(b => b.AddedAt)
            .ThenBy(b => b.Id)
            .Select(b => new { b.Id, b.WorkId, b.Format, b.Title, b.Authors, b.Narrators, b.WorkIds, b.SeriesId, b.SeriesPosition, b.WorkLinkSource })
            .ToListAsync(cancellationToken);
        if (books.Count < 2) return 0;

        var paths = files.ToDictionary(b => b.Id, b => b.Files);
        var firstAuthors = await FirstAuthorsAsync(cancellationToken);
        var matched = (await context.CatalogLinks.AsNoTracking()
            .Where(l => (l.ProviderId == OpenLibraryPlugin || l.ProviderId == WorkIdSources.WikidataPlugin) && l.MediaItemId != null && l.ExternalId != null)
            .Select(l => new { l.MediaItemId, l.ProviderId, l.ExternalId })
            .ToListAsync(cancellationToken))
            .ToLookup(l => l.MediaItemId.GetValueOrDefault(), l => $"{(l.ProviderId == OpenLibraryPlugin ? WorkIdSources.OpenLibrary : WorkIdSources.Wikidata)}:{l.ExternalId}");

        var joins = EditionJoins.Find(books.Select(b => new JoinableEdition(b.Id, b.WorkId.GetValueOrDefault(), b.Format)
        {
            AuthorId = firstAuthors.TryGetValue(b.Id, out var author) ? author : null,
            Titles = BookFolders.TitlesOf(b.Title, BookNames.SplitPeople(b.Authors).FirstOrDefault(), BookNames.SplitPeople(b.Narrators), paths.GetValueOrDefault(b.Id) ?? [], roots),
            WorkIds = WithMatches(b.WorkIds ?? [], matched[b.Id].ToList()),
            SeriesId = b.SeriesId,
            Position = b.SeriesPosition,
            IsSetByHand = b.WorkLinkSource == BookWorkLinkSource.Manual
        }).ToList());
        foreach (var join in joins)
        {
            await context.Books.Where(b => b.WorkId == join.MergedId).ExecuteUpdateAsync(set => set.SetProperty(b => b.WorkId, join.KeptId).SetProperty(b => b.WorkLinkSource, BookWorkLinkSource.Provider), cancellationToken);
            await _references.ShareSeriesAsync(join.KeptId, cancellationToken);
            logger.LogInformation("Linked {Titles} as editions of one book.", string.Join(" and ", books.Where(b => b.WorkId == join.MergedId || b.WorkId == join.KeptId).Select(b => b.Title).Distinct()));
        }
        return joins.Count;
    }

    private static List<string> WithMatches(List<string> known, List<string> matched) =>
        [.. WorkIdSources.From(WorkIdSources.OpenLibrary, matched).Any() ? known.Except(WorkIdSources.From(WorkIdSources.OpenLibrary, known)) : known, .. matched];

    private async Task<int> JoinSeriesAsync(Dictionary<Guid, IReadOnlyList<string>> folders, CancellationToken cancellationToken)
    {
        var series = await context.BookSeries.AsNoTracking()
            .Select(s => new { s.Id, s.Name, s.MatchKey })
            .ToListAsync(cancellationToken);
        if (series.Count < 2) return 0;

        var books = (await context.Books.AsNoTracking()
            .Where(b => b.SeriesId != null)
            .Select(b => new { b.Id, b.SeriesId, b.WorkId, b.SeriesPosition, b.LockedFields })
            .ToListAsync(cancellationToken)).ToLookup(b => b.SeriesId);
        var firstAuthors = await FirstAuthorsAsync(cancellationToken);
        var otherNames = (await context.BookSeriesNames.AsNoTracking().Select(n => new { n.BookSeriesId, n.MatchKey }).ToListAsync(cancellationToken)).ToLookup(n => n.BookSeriesId, n => n.MatchKey);
        var keys = series.ToDictionary(s => s.Id, s => (IReadOnlyCollection<string>)[s.MatchKey, .. otherNames[s.Id]]);
        var keptApart = await KeptApartAsync(KeptApartKind.BookSeries, cancellationToken);

        var joinable = series.Select(s => new JoinableSeries(s.Id, s.Name)
        {
            AuthorIds = books[s.Id].Where(b => firstAuthors.ContainsKey(b.Id)).Select(b => firstAuthors[b.Id]).ToHashSet(),
            Books = books[s.Id].Select(b => new PlacedBook(b.WorkId, b.SeriesPosition)).ToList(),
            Folders = books[s.Id].SelectMany(b => folders.GetValueOrDefault(b.Id) ?? []).Distinct().Select(folder => SeriesJoins.FolderKey(folder, s.Name)).OfType<string>().ToHashSet(),
            IsSetByHand = books[s.Id].Any(b => b.LockedFields.Contains(nameof(Book.Series), StringComparer.OrdinalIgnoreCase)),
            HasOtherNames = otherNames.Contains(s.Id)
        }).ToList();

        var joins = SeriesJoins.Find(joinable, (one, other) => keptApart.Covers(keys[one.Id], keys[other.Id]));
        foreach (var join in joins)
        {
            var pair = await context.BookSeries.Where(s => s.Id == join.KeptId || s.Id == join.MergedId).ToDictionaryAsync(s => s.Id, cancellationToken);
            await RenumberAsync(join, cancellationToken);
            await ReadingNames.MergeAsync(context, pair[join.KeptId], pair[join.MergedId], cancellationToken);
            context.ChangeTracker.Clear();
            logger.LogInformation("Joined the book series {Merged} with {Kept}: the same author, and names and numbers that fit together.", pair[join.MergedId].Name, pair[join.KeptId].Name);
        }
        return joins.Count;
    }

    private async Task RenumberAsync(Join join, CancellationToken cancellationToken)
    {
        var books = (await context.Books.AsNoTracking()
            .Where(b => b.SeriesId == join.KeptId || b.SeriesId == join.MergedId)
            .OrderBy(b => b.AddedAt)
            .ThenBy(b => b.Id)
            .Select(b => new { b.Id, b.WorkId, b.SeriesPosition, b.SeriesId })
            .ToListAsync(cancellationToken)).ToLookup(b => b.SeriesId, b => new NumberedBook(b.Id, b.WorkId, b.SeriesPosition));
        foreach (var (id, number) in SeriesJoins.Renumber(books[join.KeptId].ToList(), books[join.MergedId].ToList()))
        {
            await context.Books.Where(b => b.Id == id).ExecuteUpdateAsync(set => set.SetProperty(b => b.SeriesPosition, number), cancellationToken);
        }
    }

    private async Task<List<Shelved>> FilesAsync(CancellationToken cancellationToken) =>
        (await context.Books.AsNoTracking()
            .Where(b => b.MissingSince == null)
            .Select(b => new { b.Id, Files = b.MediaParts.OrderBy(p => p.PartNumber).ThenBy(p => p.FilePath).Select(p => p.FilePath).ToList() })
            .AsSplitQuery()
            .ToListAsync(cancellationToken))
        .Select(b => new Shelved(b.Id, b.Files))
        .ToList();

    private async Task<Dictionary<Guid, Guid>> FirstAuthorsAsync(CancellationToken cancellationToken) =>
        (await CreditsAsync(cancellationToken)).GroupBy(c => c.BookId).ToDictionary(book => book.Key, book => book.OrderBy(c => c.Order).First().PersonId);

    private async Task<List<Credit>> CreditsAsync(CancellationToken cancellationToken) =>
        (await context.MediaCastMembers.AsNoTracking()
            .Where(c => c.MediaItem is Book && c.Roles.HasFlag(MediaCastRole.Author))
            .Select(c => new { c.MediaItemId, c.ActorId, c.Actor.Name, c.Order, c.MediaItem.LockedFields, IsInFilms = c.Actor.TmdbId != 0 || c.Actor.TvdbId != 0 })
            .ToListAsync(cancellationToken))
        .Select(c => new Credit(c.MediaItemId, c.ActorId, c.Name, c.Order, c.LockedFields.Contains(nameof(Book.Cast), StringComparer.OrdinalIgnoreCase), c.IsInFilms))
        .ToList();

    private async Task<KeptApartPairs> KeptApartAsync(KeptApartKind kind, CancellationToken cancellationToken) =>
        new((await context.KeptApart.AsNoTracking().Where(k => k.Kind == kind).Select(k => new { k.MatchKey, k.OtherKey }).ToListAsync(cancellationToken)).Select(k => (k.MatchKey, k.OtherKey)).ToHashSet());

    private sealed record KeptApartPairs(HashSet<(string, string)> Pairs)
    {
        public bool Covers(IReadOnlyCollection<string> one, IReadOnlyCollection<string> other) =>
            Pairs.Count > 0 && one.Any(key => other.Any(twin => Pairs.Contains((key, twin)) || Pairs.Contains((twin, key))));
    }
}
