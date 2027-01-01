using SharpCompress.Archives;
using SharpCompress.Archives.Rar;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using Vora.Application.Books.Files;

namespace Vora.Application.Comics.Archives;

internal sealed class PackedComicArchive : ComicArchive
{
    private readonly LoopGuardStream _file;
    private readonly IArchive _archive;
    private readonly ComicLimits _limits;
    private readonly List<ComicEntry> _entries = [];
    private readonly Dictionary<string, IArchiveEntry> _byName = new(StringComparer.Ordinal);

    public PackedComicArchive(FileStream file, BookFileFormat format, ComicLimits limits)
    {
        _limits = limits;
        _file = new LoopGuardStream(file);
        IArchive? archive = null;
        try
        {
            archive = Guard<IArchive>(() => format == BookFileFormat.ComicRar ? RarArchive.Open(_file, null) : SevenZipArchive.Open(_file, null));
            _archive = archive;
            MustReadInOrder = Guard(() =>
            {
                ReadEntries();
                return format == BookFileFormat.ComicSevenZip || _archive.IsSolid;
            });
        }
        catch
        {
            archive?.Dispose();
            _file.Dispose();
            throw;
        }
    }

    public override IReadOnlyList<ComicEntry> Entries => _entries;

    public override bool MustReadInOrder { get; }

    public override byte[] Read(ComicEntry entry, CancellationToken cancellationToken) => Guard(() =>
    {
        using var source = _byName[entry.Name].OpenEntryStream();
        return Checked(entry, ReadAll(source, entry.Name, _limits.MaxPageBytes, cancellationToken));
    });

    public override byte[] ReadHead(ComicEntry entry, int length, CancellationToken cancellationToken) => Guard(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var source = _byName[entry.Name].OpenEntryStream();
        var head = new byte[length];
        return head[..source.ReadAtLeast(head, length, throwOnEndOfStream: false)];
    });

    public override void ReadInOrder(Func<ComicEntry, bool> isWanted, Action<ComicEntry, byte[]> onRead, CancellationToken cancellationToken)
    {
        var wanted = _entries.Where(isWanted).ToDictionary(entry => entry.Name, StringComparer.Ordinal);
        using var reader = Guard(_archive.ExtractAllEntries);
        while (wanted.Count > 0 && Guard(reader.MoveToNextEntry))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.Entry.IsDirectory || !wanted.Remove(CleanName(reader.Entry.Key), out var entry)) continue;
            var content = Guard(() =>
            {
                using var source = reader.OpenEntryStream();
                return Checked(entry, ReadAll(source, entry.Name, _limits.MaxPageBytes, cancellationToken));
            });
            onRead(entry, content);
        }
    }

    public override void Dispose()
    {
        _archive.Dispose();
        _file.Dispose();
    }

    private void ReadEntries()
    {
        var checks = new ComicEntryChecks(_limits);
        foreach (var entry in _archive.Entries)
        {
            checks.CountOne();
            var name = checks.NameOf(entry.Key);
            if (entry.IsDirectory || name.Length == 0 || entry.LinkTarget != null) continue;
            if (entry.IsEncrypted) throw new BookFileException(BookFileProblem.Protected, "The archive needs a password.");
            if (entry.IsSplitAfter || entry.VolumeIndexFirst != entry.VolumeIndexLast)
            {
                throw new BookFileException(BookFileProblem.Unsupported, "The archive is one part of a set.");
            }
            checks.CheckSize(name, entry.Size, entry.CompressedSize > 0 ? entry.CompressedSize : null);
            if (_byName.TryAdd(name, entry)) _entries.Add(new ComicEntry(name, entry.Size));
        }
    }

    private static byte[] Checked(ComicEntry entry, byte[] content) =>
        entry.Length >= 0 && content.LongLength != entry.Length
            ? throw new BookFileException(BookFileProblem.Damaged, $"{entry.Name} in the archive is damaged.")
            : content;

    private static string CleanName(string? name) => (name ?? string.Empty).Replace('\\', '/').TrimStart('/');

    private static T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is BookFileException or OperationCanceledException or UnauthorizedAccessException)
        {
            throw;
        }
        catch (CryptographicException ex)
        {
            throw new BookFileException(BookFileProblem.Protected, "The archive needs a password.", ex);
        }
        catch (OutOfMemoryException ex)
        {
            throw new BookFileException(BookFileProblem.TooLarge, "The archive needs more memory than Vora allows.", ex);
        }
        catch (IOException ex) when (ex is not EndOfStreamException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new BookFileException(BookFileProblem.Damaged, "The archive is damaged and can't be read.", ex);
        }
    }
}
