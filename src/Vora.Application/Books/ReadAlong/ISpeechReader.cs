namespace Vora.Application.Books.ReadAlong;

public sealed record SpeechRequest(IReadOnlyList<BookFile> Audio, double StartSeconds, double LengthSeconds, string ModelPath, SpeechModel Model, string? Language);

public interface ISpeechReader
{
    bool IsAvailable { get; }
    Task<IReadOnlyList<SpokenWord>> ReadAsync(SpeechRequest request, CancellationToken cancellationToken = default);
}

public sealed class SpeechReaderException(string message, Exception? inner = null) : Exception(message, inner);
