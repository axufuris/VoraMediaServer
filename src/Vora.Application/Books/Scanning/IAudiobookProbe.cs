namespace Vora.Application.Books.Scanning;

public sealed record AudioChapter(double StartSeconds, double EndSeconds, string? Title);

public sealed record AudiobookFileFacts(
    double DurationSeconds,
    string? Codec,
    int? Channels,
    long? BitrateBps,
    IReadOnlyList<AudioChapter> Chapters);

public interface IAudiobookProbe
{
    Task<AudiobookFileFacts?> ReadAsync(string filePath, CancellationToken cancellationToken = default);
}
