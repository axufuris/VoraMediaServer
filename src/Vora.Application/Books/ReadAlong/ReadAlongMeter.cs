using System.Collections.Concurrent;

namespace Vora.Application.Books.ReadAlong;

public interface IReadAlongMeter
{
    double Read(Guid ebookId, Guid audiobookId);
    void Report(Guid ebookId, Guid audiobookId, double done);
    void Clear(Guid ebookId, Guid audiobookId);
}

public sealed class ReadAlongMeter : IReadAlongMeter
{
    private readonly ConcurrentDictionary<(Guid Ebook, Guid Audiobook), double> _done = new();

    public double Read(Guid ebookId, Guid audiobookId) => _done.GetValueOrDefault((ebookId, audiobookId));

    public void Report(Guid ebookId, Guid audiobookId, double done) => _done[(ebookId, audiobookId)] = Math.Clamp(done, 0, 1);

    public void Clear(Guid ebookId, Guid audiobookId) => _done.TryRemove((ebookId, audiobookId), out _);
}
