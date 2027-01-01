using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Comics.Scanning;
using Vora.Application.Tasks;

namespace Vora.Application.Books.Editing;

public sealed record SavedEdit(Guid? ComicSeriesId, string? FormerCoverUrl);

public sealed record NamesMerged(NameChange Change, IReadOnlyList<Guid> ComicSeriesIds)
{
    public static readonly NamesMerged NotFound = new(NameChange.NotFound, []);
}

public sealed record NameForgotten(bool IsFound, IReadOnlyList<Guid> LibraryIds);

public interface IReadingEditRepository
{
    Task<BookEdits?> GetBookAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task<ComicSeriesEdits?> GetComicSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default);
    Task<ComicIssueEdits?> GetComicIssueAsync(Guid issueId, CancellationToken cancellationToken = default);
    Task<SavedEdit?> SaveBookAsync(Guid bookId, BookEdits edits, CancellationToken cancellationToken = default);
    Task<SavedEdit?> SaveComicSeriesAsync(Guid seriesId, ComicSeriesEdits edits, CancellationToken cancellationToken = default);
    Task<SavedEdit?> SaveComicIssueAsync(Guid issueId, ComicIssueEdits edits, CancellationToken cancellationToken = default);
}

public interface IReadingNameRepository
{
    Task<KnownNamesVM?> GetAsync(NamedKind kind, Guid id, CancellationToken cancellationToken = default);
    Task<NameChange> RenameAsync(NamedKind kind, Guid id, string name, CancellationToken cancellationToken = default);
    Task<NameChange> AddNameAsync(Guid personId, string name, CancellationToken cancellationToken = default);
    Task<NamesMerged> MergeAsync(NamedKind kind, Guid keptId, Guid mergedId, CancellationToken cancellationToken = default);
    Task<NameForgotten> ForgetAsync(NamedKind kind, Guid id, Guid nameId, CancellationToken cancellationToken = default);
}

public interface IReadingEditManager
{
    Task<BookEdits?> GetBookAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task<ComicSeriesEdits?> GetComicSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default);
    Task<ComicIssueEdits?> GetComicIssueAsync(Guid issueId, CancellationToken cancellationToken = default);
    Task<bool> SaveBookAsync(Guid bookId, BookEdits edits, CancellationToken cancellationToken = default);
    Task<bool> SaveComicSeriesAsync(Guid seriesId, ComicSeriesEdits edits, CancellationToken cancellationToken = default);
    Task<bool> SaveComicIssueAsync(Guid issueId, ComicIssueEdits edits, CancellationToken cancellationToken = default);
    Task<KnownNamesVM?> GetNamesAsync(NamedKind kind, Guid id, CancellationToken cancellationToken = default);
    Task<NameChange> RenameAsync(NamedKind kind, Guid id, string? name, CancellationToken cancellationToken = default);
    Task<NameChange> AddNameAsync(Guid personId, string? name, CancellationToken cancellationToken = default);
    Task<NameChange> MergeAsync(NamedKind kind, Guid keptId, Guid mergedId, CancellationToken cancellationToken = default);
    Task<bool> ForgetNameAsync(NamedKind kind, Guid id, Guid nameId, CancellationToken cancellationToken = default);
}

public sealed class ReadingEditManager(
    IReadingEditRepository edits,
    IReadingNameRepository names,
    IComicScanRepository comics,
    IArtworkThumbnailService thumbnails,
    ITaskQueueManager tasks,
    IClientNotifier notifier) : IReadingEditManager
{
    public Task<BookEdits?> GetBookAsync(Guid bookId, CancellationToken cancellationToken = default) => edits.GetBookAsync(bookId, cancellationToken);

    public Task<ComicSeriesEdits?> GetComicSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default) => edits.GetComicSeriesAsync(seriesId, cancellationToken);

    public Task<ComicIssueEdits?> GetComicIssueAsync(Guid issueId, CancellationToken cancellationToken = default) => edits.GetComicIssueAsync(issueId, cancellationToken);

    public async Task<bool> SaveBookAsync(Guid bookId, BookEdits wanted, CancellationToken cancellationToken = default)
    {
        wanted.Title = wanted.Title.Trim();
        (wanted.SortTitle, wanted.Subtitle, wanted.Overview) = (Text(wanted.SortTitle), Text(wanted.Subtitle), Text(wanted.Overview));
        (wanted.SeriesName, wanted.Publisher, wanted.Language) = (Text(wanted.SeriesName), Text(wanted.Publisher), Text(wanted.Language));
        (wanted.Authors, wanted.Narrators, wanted.Genres) = (List(wanted.Authors), List(wanted.Narrators), List(wanted.Genres));
        wanted.AgeRating = BookAgeRatings.Known(wanted.AgeRating) ?? Text(wanted.AgeRating);
        wanted.LockedFields = Locks(EditableFields.Book, wanted.LockedFields);
        return await FinishAsync(bookId, await edits.SaveBookAsync(bookId, wanted, cancellationToken), cancellationToken);
    }

    public async Task<bool> SaveComicSeriesAsync(Guid seriesId, ComicSeriesEdits wanted, CancellationToken cancellationToken = default)
    {
        wanted.Title = wanted.Title.Trim();
        (wanted.SortTitle, wanted.Overview, wanted.Publisher) = (Text(wanted.SortTitle), Text(wanted.Overview), Text(wanted.Publisher));
        wanted.AgeRating = BookAgeRatings.Known(wanted.AgeRating) ?? Text(wanted.AgeRating);
        wanted.LockedFields = Locks(EditableFields.ComicSeries, wanted.LockedFields);
        return await FinishAsync(seriesId, await edits.SaveComicSeriesAsync(seriesId, wanted, cancellationToken), cancellationToken);
    }

    public async Task<bool> SaveComicIssueAsync(Guid issueId, ComicIssueEdits wanted, CancellationToken cancellationToken = default)
    {
        wanted.Title = wanted.Title.Trim();
        (wanted.SortTitle, wanted.StoryTitle, wanted.Overview, wanted.Publisher) = (Text(wanted.SortTitle), Text(wanted.StoryTitle), Text(wanted.Overview), Text(wanted.Publisher));
        wanted.AgeRating = BookAgeRatings.Known(wanted.AgeRating) ?? Text(wanted.AgeRating);
        wanted.Genres = List(wanted.Genres);
        foreach (var credit in wanted.Credits) credit.Names = List(credit.Names);
        wanted.LockedFields = Locks(EditableFields.ComicIssue, wanted.LockedFields);
        return await FinishAsync(issueId, await edits.SaveComicIssueAsync(issueId, wanted, cancellationToken), cancellationToken);
    }

    public Task<KnownNamesVM?> GetNamesAsync(NamedKind kind, Guid id, CancellationToken cancellationToken = default) => names.GetAsync(kind, id, cancellationToken);

    public async Task<NameChange> RenameAsync(NamedKind kind, Guid id, string? name, CancellationToken cancellationToken = default) =>
        Text(name) is { } wanted ? await names.RenameAsync(kind, id, wanted, cancellationToken) : NameChange.NotAllowed;

    public async Task<NameChange> AddNameAsync(Guid personId, string? name, CancellationToken cancellationToken = default) =>
        Text(name) is { } wanted ? await names.AddNameAsync(personId, wanted, cancellationToken) : NameChange.NotAllowed;

    public async Task<NameChange> MergeAsync(NamedKind kind, Guid keptId, Guid mergedId, CancellationToken cancellationToken = default)
    {
        if (keptId == mergedId) return NameChange.NotAllowed;
        var merged = await names.MergeAsync(kind, keptId, mergedId, cancellationToken);
        foreach (var seriesId in merged.ComicSeriesIds)
        {
            await comics.RefreshSeriesAsync(seriesId, cancellationToken);
            await notifier.NotifyMediaItemUpdatedAsync(seriesId);
        }
        return merged.Change;
    }

    public async Task<bool> ForgetNameAsync(NamedKind kind, Guid id, Guid nameId, CancellationToken cancellationToken = default)
    {
        var forgotten = await names.ForgetAsync(kind, id, nameId, cancellationToken);
        foreach (var libraryId in forgotten.LibraryIds) tasks.QueueScanLibrary(libraryId);
        return forgotten.IsFound;
    }

    private async Task<bool> FinishAsync(Guid itemId, SavedEdit? saved, CancellationToken cancellationToken)
    {
        if (saved == null) return false;
        if (saved.FormerCoverUrl != null) thumbnails.RemoveThumbnailsForSource(saved.FormerCoverUrl);
        if (saved.ComicSeriesId is { } seriesId) await comics.RefreshSeriesAsync(seriesId, cancellationToken);
        await notifier.NotifyMediaItemUpdatedAsync(itemId);
        return true;
    }

    private static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static List<string> List(IEnumerable<string>? values) =>
        (values ?? []).Select(Text).OfType<string>().DistinctBy(value => value.ToLowerInvariant()).ToList();

    private static List<string> Locks(IReadOnlyList<string> editable, IEnumerable<string>? fields)
    {
        var wanted = (fields ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return editable.Where(wanted.Contains).ToList();
    }
}
