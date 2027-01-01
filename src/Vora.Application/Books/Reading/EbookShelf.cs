using System.Collections.Concurrent;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Kindle;

namespace Vora.Application.Books.Reading;

public interface IEbookShelf
{
    Ebook Open(string bookPath, string convertedFolder, CancellationToken cancellationToken = default);
    string FindEpub(string bookPath, string convertedFolder, CancellationToken cancellationToken = default);
}

public sealed class EbookShelf : IEbookShelf
{
    private const int MostBooks = 16;
    private const string ConversionVersion = "1";

    private readonly Lock _gate = new();
    private readonly LinkedList<(BookKey Key, Lazy<Ebook> Book)> _books = [];
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _conversions = new(StringComparer.Ordinal);

    public Ebook Open(string bookPath, string convertedFolder, CancellationToken cancellationToken = default) =>
        OpenEpub(FindEpub(bookPath, convertedFolder, cancellationToken));

    public string FindEpub(string bookPath, string convertedFolder, CancellationToken cancellationToken = default)
    {
        var check = BookFileSniffer.Check(bookPath);
        if (!check.IsBook) throw new BookFileException(BookFileProblem.NotABook, check.Reason ?? "The file isn't a book.");
        return check.Format switch
        {
            BookFileFormat.Epub => bookPath,
            BookFileFormat.Mobi or BookFileFormat.Azw3 => Convert(bookPath, convertedFolder, cancellationToken),
            _ => throw new BookFileException(BookFileProblem.Unsupported, $"Vora can't show a {check.Format} file in the e-book reader.")
        };
    }

    private Ebook OpenEpub(string path)
    {
        var key = BookKey.Of(path);
        Lazy<Ebook> book;
        lock (_gate)
        {
            var node = _books.First;
            while (node is not null && node.Value.Key != key) node = node.Next;
            if (node is null)
            {
                node = new LinkedListNode<(BookKey, Lazy<Ebook>)>((key, new Lazy<Ebook>(() => Ebook.Open(path))));
                if (_books.Count >= MostBooks) _books.RemoveLast();
            }
            else
            {
                _books.Remove(node);
            }
            _books.AddFirst(node);
            book = node.Value.Book;
        }

        try
        {
            return book.Value;
        }
        catch
        {
            lock (_gate) _books.Remove((key, book));
            throw;
        }
    }

    private string Convert(string path, string folder, CancellationToken cancellationToken)
    {
        var key = BookKey.Of(path);
        var name = ConvertedBookFiles.NameFor(path);
        var target = Path.Combine(folder, $"{name}-{ConvertedBookFiles.Hash($"{key.Length}|{key.Changed}|{ConversionVersion}")}.epub");
        if (File.Exists(target)) return target;

        var gate = _conversions.GetOrAdd(target, _ => new SemaphoreSlim(1, 1));
        gate.Wait(cancellationToken);
        try
        {
            if (File.Exists(target)) return target;
            Directory.CreateDirectory(folder);
            var unfinished = Path.Combine(folder, $"{name}-{Guid.NewGuid():N}.tmp");
            try
            {
                using (var book = KindleFile.Open(path))
                using (var output = new FileStream(unfinished, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    book.ConvertToEpub(output, cancellationToken);
                }
                File.Move(unfinished, target, overwrite: true);
            }
            finally
            {
                File.Delete(unfinished);
            }
            RemoveOlder(folder, name, target);
            return target;
        }
        finally
        {
            gate.Release();
            _conversions.TryRemove(target, out _);
        }
    }

    private static void RemoveOlder(string folder, string name, string current)
    {
        foreach (var older in Directory.EnumerateFiles(folder, name + "-*.epub").Where(file => !string.Equals(Path.GetFileName(file), Path.GetFileName(current), StringComparison.Ordinal)))
        {
            try
            {
                File.Delete(older);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed record BookKey(string Path, long Length, long Changed)
    {
        public static BookKey Of(string path)
        {
            var file = new FileInfo(path);
            return new BookKey(path, file.Length, file.LastWriteTimeUtc.Ticks);
        }
    }
}
