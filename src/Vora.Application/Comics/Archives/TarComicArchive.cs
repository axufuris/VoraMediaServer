using System.Formats.Tar;
using Vora.Application.Books.Files;

namespace Vora.Application.Comics.Archives;

internal sealed class TarComicArchive : ComicArchive
{
    private readonly FileStream _file;
    private readonly Dictionary<string, (long Offset, long Length)> _places = new(StringComparer.Ordinal);
    private readonly List<ComicEntry> _entries = [];

    public TarComicArchive(string path, ComicLimits limits)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            ReadEntries(limits);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or FormatException or ArgumentException)
        {
            _file.Dispose();
            throw new BookFileException(BookFileProblem.Damaged, "The archive is damaged and can't be opened.", ex);
        }
        catch
        {
            _file.Dispose();
            throw;
        }
    }

    public override IReadOnlyList<ComicEntry> Entries => _entries;

    public override bool MustReadInOrder => false;

    public override byte[] Read(ComicEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (offset, length) = _places[entry.Name];
        var content = new byte[length];
        _file.Position = offset;
        _file.ReadExactly(content);
        return content;
    }

    public override void ReadInOrder(Func<ComicEntry, bool> isWanted, Action<ComicEntry, byte[]> onRead, CancellationToken cancellationToken)
    {
        foreach (var entry in _entries.Where(isWanted)) onRead(entry, Read(entry, cancellationToken));
    }

    public override void Dispose() => _file.Dispose();

    private void ReadEntries(ComicLimits limits)
    {
        var checks = new ComicEntryChecks(limits);
        using var reader = new TarReader(_file, leaveOpen: true);
        while (reader.GetNextEntry() is { } entry)
        {
            checks.CountOne();
            var name = checks.NameOf(entry.Name);
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile) || name.Length == 0) continue;
            if (entry.DataOffset < 0 || entry.DataOffset + entry.Length > _file.Length)
            {
                throw new BookFileException(BookFileProblem.Damaged, "The archive is cut short.");
            }
            checks.CheckSize(name, entry.Length, null);
            if (_places.TryAdd(name, (entry.DataOffset, entry.Length))) _entries.Add(new ComicEntry(name, entry.Length));
        }
    }
}
