using System.Collections.Frozen;
using Vora.Application.Books.Files;

namespace Vora.Application.Comics.Archives;

internal sealed record ComicEntry(string Name, long Length);

internal abstract class ComicArchive : IDisposable
{
    private static readonly FrozenSet<string> PageExtensions =
        new[] { ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".webp", ".gif", ".bmp", ".tif", ".tiff", ".avif", ".jxl" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public abstract IReadOnlyList<ComicEntry> Entries { get; }

    public abstract bool MustReadInOrder { get; }

    public abstract byte[] Read(ComicEntry entry, CancellationToken cancellationToken);

    public virtual byte[] ReadHead(ComicEntry entry, int length, CancellationToken cancellationToken) => Read(entry, cancellationToken);

    public abstract void ReadInOrder(Func<ComicEntry, bool> isWanted, Action<ComicEntry, byte[]> onRead, CancellationToken cancellationToken);

    public abstract void Dispose();

    public static ComicArchive Open(string path, BookFileFormat format, ComicLimits limits) => format switch
    {
        BookFileFormat.ComicZip => new ZipComicArchive(path, limits),
        BookFileFormat.ComicTar => new TarComicArchive(path, limits),
        BookFileFormat.ComicRar or BookFileFormat.ComicSevenZip => new PackedComicArchive(path, format, limits),
        _ => throw new BookFileException(BookFileProblem.Unsupported, "The file isn't a comic archive.")
    };

    public static IReadOnlyList<ComicEntry> PagesIn(IEnumerable<ComicEntry> entries, ComicLimits limits)
    {
        var pages = entries.Where(entry => IsPage(entry.Name)).OrderBy(entry => entry.Name, NaturalPathComparer.Instance).ToList();
        if (pages.Count > limits.MaxPages) throw new BookFileException(BookFileProblem.TooManyEntries, $"The comic holds more than {limits.MaxPages} pages.");
        return pages;
    }

    public static bool IsPage(string name)
    {
        var folders = name.Split('/');
        return PageExtensions.Contains(Path.GetExtension(name))
            && !folders.Any(folder => folder.StartsWith('.') || folder.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase));
    }

    protected static byte[] ReadAll(Stream source, string name, long maxBytes, CancellationToken cancellationToken)
    {
        using var content = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (content.Length + read > maxBytes) throw new BookFileException(BookFileProblem.TooLarge, $"{name} unpacks to more than Vora allows.");
            content.Write(buffer, 0, read);
        }
        return content.ToArray();
    }
}
