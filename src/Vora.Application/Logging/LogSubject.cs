namespace Vora.Application.Logging;

/// <summary>
/// What a log line is about. Hand it to <c>ILogger.BeginScope</c> and every line written inside carries it, whichever class writes it.
/// Subjects inside each other are merged, so a scan names its library once and each file only adds itself.
/// </summary>
public sealed record LogSubject
{
    public string? Library { get; init; }
    public Guid? LibraryId { get; init; }
    public string? Item { get; init; }
    public Guid? ItemId { get; init; }
    public string? Job { get; init; }

    public static LogSubject? Within(LogSubject? outer, LogSubject inner)
    {
        if (outer == null) return inner;
        var isSameItem = inner.ItemId == null && inner.Item == null;
        return new LogSubject
        {
            Library = inner.Library ?? (inner.LibraryId == null || inner.LibraryId == outer.LibraryId ? outer.Library : null),
            LibraryId = inner.LibraryId ?? outer.LibraryId,
            Item = isSameItem || (inner.ItemId != null && inner.ItemId == outer.ItemId) ? inner.Item ?? outer.Item : inner.Item,
            ItemId = isSameItem || (inner.Item != null && inner.Item == outer.Item) ? inner.ItemId ?? outer.ItemId : inner.ItemId,
            Job = inner.Job ?? outer.Job
        };
    }

    public override string ToString() => string.Join(", ", Parts());

    private IEnumerable<string> Parts()
    {
        if (Library is { } library) yield return $"library: {LogValue.SingleLine(library)}";
        else if (LibraryId is { } libraryId) yield return $"library: {libraryId}";
        if (Item is { } item) yield return $"item: {LogValue.SingleLine(item)}";
        if (ItemId is { } itemId) yield return $"item id: {itemId}";
        if (Job is { } job) yield return $"job: {job}";
    }
}

public static class ReadingJobs
{
    public const string Scan = "Scan";
    public const string Genres = "Genres";
    public const string Details = "Details";
    public const string ReadAlong = "Read-along";
    public const string Reading = "Reading";
    public const string Audio = "Audio";
    public const string Panels = "Panels";
    public const string Text = "Text";
    public const string ReaderApp = "Reading app";
}
