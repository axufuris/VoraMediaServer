using System.Globalization;
using Microsoft.Extensions.Logging;
using Vora.Application.Comics;
using Vora.Application.Logging;
using Vora.Application.Media;

namespace Vora.Application.Books.Activity;

public sealed class ReaderErrorDto
{
    public string? Kind { get; set; }
    public string? Message { get; set; }
    public Guid? ItemId { get; set; }
    public string? Position { get; set; }
    public string? Version { get; set; }
}

public interface IReaderErrorManager
{
    Task<bool> ReportAsync(Guid profileId, ReadingDevice device, ReaderErrorDto error, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public interface IReaderErrorLimiter
{
    bool Allows(Guid profileId, string device);
}

public sealed class ReaderErrorManager(IBookRepository books, IComicRepository comics, IReaderErrorLimiter limiter, ILoggerFactory loggers) : IReaderErrorManager
{
    public const string Category = "Vora.Clients.Reading";
    private const int LongestMessage = 500;
    private const int LongestName = 100;
    private const int LongestPosition = 200;

    private readonly ILogger logger = loggers.CreateLogger(Category);

    public async Task<bool> ReportAsync(Guid profileId, ReadingDevice device, ReaderErrorDto error, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (!limiter.Allows(profileId, device.Id ?? device.DeviceName ?? string.Empty)) return false;

        using var about = logger.BeginScope(await AboutAsync(error.ItemId, access, cancellationToken) ?? new LogSubject { Job = ReadingJobs.Reading });
        logger.LogWarning(
            "{Kind} failed in {App} on {Device} at {Position}: {Message}",
            KindOf(error.Kind),
            string.Join(' ', new[] { Text(device.ClientName, LongestName) ?? "an unknown app", Text(error.Version, LongestName) }.Where(part => part != null)),
            Text(device.DeviceName, LongestName) ?? "an unknown device",
            PositionOf(error.Position) ?? "an unknown place",
            Text(error.Message, LongestMessage) ?? "no message");
        return true;
    }

    private async Task<LogSubject?> AboutAsync(Guid? itemId, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        if (itemId is not { } id) return null;
        if ((await books.GetItemsAsync([id], null, access, cancellationToken)).FirstOrDefault() is { } book)
        {
            return new LogSubject { LibraryId = book.LibraryId, Item = book.Title, ItemId = id, Job = ReadingJobs.Reading };
        }
        return (await comics.GetIssueItemsAsync([id], null, access, cancellationToken)).FirstOrDefault() is { } issue
            ? new LogSubject { LibraryId = issue.LibraryId, Item = issue.Title, ItemId = id, Job = ReadingJobs.Reading }
            : null;
    }

    private static string KindOf(string? kind) => kind?.ToLowerInvariant() switch
    {
        "chapter" => "A chapter",
        "page" => "A page",
        "narration" => "Read-along audio",
        "audio" => "Audio",
        "reader" => "The reader",
        "open" => "Opening",
        _ => "Something"
    };

    private static string? PositionOf(string? position)
    {
        if (EbookPlaceSummary.Of(position) is not { } place) return position?.TrimStart().StartsWith('{') == true ? null : Text(position, LongestPosition);
        var parts = new[] { place.Href, place.ChapterProgress is { } progress ? string.Create(CultureInfo.InvariantCulture, $"{progress * 100:0}% of the chapter") : null };
        return Text(string.Join(", ", parts.Where(part => part != null)), LongestPosition);
    }

    private static string? Text(string? value, int longest)
    {
        var line = new string((value ?? string.Empty).Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return line.Length == 0 ? null : line.Length > longest ? line[..longest] : line;
    }
}
