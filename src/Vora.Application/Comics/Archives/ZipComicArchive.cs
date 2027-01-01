using Vora.Application.Books.Files;

namespace Vora.Application.Comics.Archives;

internal sealed class ZipComicArchive : ComicArchive
{
    private readonly BookArchive _zip;
    private readonly long _maxPageBytes;

    public ZipComicArchive(FileStream file, ComicLimits limits)
    {
        _zip = BookArchive.Open(file, limits.ForBookArchive());
        _maxPageBytes = limits.MaxPageBytes;
        Entries = _zip.Entries.Select(entry => new ComicEntry(entry.Name, entry.Length)).ToList();
    }

    public override IReadOnlyList<ComicEntry> Entries { get; }

    public override bool MustReadInOrder => false;

    public override byte[] Read(ComicEntry entry, CancellationToken cancellationToken)
    {
        using var source = _zip.OpenRead(entry.Name);
        return ReadAll(source, entry.Name, _maxPageBytes, cancellationToken);
    }

    public override byte[] ReadHead(ComicEntry entry, int length, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var source = _zip.OpenRead(entry.Name);
        var head = new byte[length];
        return head[..source.ReadAtLeast(head, length, throwOnEndOfStream: false)];
    }

    public override void ReadInOrder(Func<ComicEntry, bool> isWanted, Action<ComicEntry, byte[]> onRead, CancellationToken cancellationToken)
    {
        foreach (var entry in Entries.Where(isWanted)) onRead(entry, Read(entry, cancellationToken));
    }

    public override void Dispose() => _zip.Dispose();
}
