using System.IO.Compression;

namespace Vora.Application.Books.Files;

public sealed record BookArchiveEntry(string Name, long Length);

public sealed class BookArchive : IDisposable
{
    private readonly Stream _stream;
    private readonly ZipArchive _zip;
    private readonly BookArchiveLimits _limits;
    private readonly List<BookArchiveEntry> _entries = [];
    private readonly Dictionary<string, ZipArchiveEntry> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ZipArchiveEntry> _byAnyCase = new(StringComparer.OrdinalIgnoreCase);

    private BookArchive(Stream stream, ZipArchive zip, BookArchiveLimits limits)
    {
        _stream = stream;
        _zip = zip;
        _limits = limits;
    }

    public BookArchiveLimits Limits => _limits;

    public IReadOnlyList<BookArchiveEntry> Entries => _entries;

    public bool HasPasswordProtectedEntries { get; private set; }

    public static BookArchive Open(string path, BookArchiveLimits? limits = null) =>
        Open(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), limits);

    public static BookArchive Open(Stream stream, BookArchiveLimits? limits = null)
    {
        limits ??= BookArchiveLimits.Default;
        ZipArchive? zip = null;
        try
        {
            ZipDirectory.RefuseTooManyEntries(stream, limits.MaxEntries);
            stream.Position = 0;
            zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var archive = new BookArchive(stream, zip, limits);
            archive.ReadEntries();
            return archive;
        }
        catch (InvalidDataException ex)
        {
            zip?.Dispose();
            stream.Dispose();
            throw new BookFileException(BookFileProblem.Damaged, "The archive is damaged and can't be opened.", ex);
        }
        catch
        {
            zip?.Dispose();
            stream.Dispose();
            throw;
        }
    }

    public bool Contains(string name) => Find(name) is not null;

    public string? ActualName(string name) => Find(name) is { } entry ? Normalize(entry.FullName) : null;

    public Stream OpenRead(string name)
    {
        var entry = Find(name) ?? throw new BookFileException(BookFileProblem.Damaged, $"{name} is missing from the archive.");
        if (entry.IsEncrypted)
        {
            throw new BookFileException(BookFileProblem.Protected, $"{name} in the archive needs a password.");
        }

        try
        {
            return new BoundedReadStream(entry.Open(), entry.Length, name);
        }
        catch (InvalidDataException ex)
        {
            throw new BookFileException(BookFileProblem.Damaged, $"{name} in the archive is damaged.", ex);
        }
    }

    public byte[] ReadBytes(string name, long? maxBytes = null)
    {
        var length = Find(name)?.Length ?? 0;
        if (length > Math.Min(maxBytes ?? _limits.MaxEntryBytes, Array.MaxLength))
        {
            throw new BookFileException(BookFileProblem.TooLarge, $"{name} in the archive is too large to read.");
        }

        using var source = OpenRead(name);
        using var content = new MemoryStream((int)length);
        source.CopyTo(content);
        return content.ToArray();
    }

    public void Dispose()
    {
        _zip.Dispose();
        _stream.Dispose();
    }

    private void ReadEntries()
    {
        if (_zip.Entries.Count > _limits.MaxEntries)
        {
            throw new BookFileException(BookFileProblem.TooManyEntries, $"The archive holds more than {_limits.MaxEntries} files.");
        }

        long total = 0;
        foreach (var entry in _zip.Entries)
        {
            var name = Normalize(entry.FullName);
            if (name.Split('/').Contains(".."))
            {
                throw new BookFileException(BookFileProblem.UnsafeEntryName, "The archive holds a file whose name points outside it.");
            }
            if (name.Length == 0 || name.EndsWith('/')) continue;

            RefuseOversized(entry, name);
            total += entry.Length;
            if (total > _limits.MaxTotalBytes)
            {
                throw new BookFileException(BookFileProblem.TooLarge, "The archive unpacks to more than Vora allows.");
            }

            if (!_byName.TryAdd(name, entry)) continue;
            _byAnyCase.TryAdd(name, entry);
            _entries.Add(new BookArchiveEntry(name, entry.Length));
            HasPasswordProtectedEntries |= entry.IsEncrypted;
        }
    }

    private void RefuseOversized(ZipArchiveEntry entry, string name)
    {
        if (entry.Length > _limits.MaxEntryBytes)
        {
            throw new BookFileException(BookFileProblem.TooLarge, $"{name} in the archive is larger than Vora allows.");
        }
        if (entry.Length > _limits.RatioCheckedFromBytes
            && entry.Length / Math.Max(1, entry.CompressedLength) > _limits.MaxCompressionRatio)
        {
            throw new BookFileException(BookFileProblem.TooCompressed, $"{name} in the archive unpacks to far more than its size, as a zip bomb does.");
        }
    }

    private ZipArchiveEntry? Find(string name) =>
        _byName.GetValueOrDefault(name) ?? _byAnyCase.GetValueOrDefault(name);

    private static string Normalize(string name) => name.Replace('\\', '/').TrimStart('/');
}
