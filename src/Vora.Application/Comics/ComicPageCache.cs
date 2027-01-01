using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Comics;

public sealed class ComicPageCache(string folder, long maxBytes, ILogger<ComicPageCache> logger, TimeProvider? time = null)
{
    private const string PageExtension = ".page";
    private const string UnfinishedExtension = ".tmp";
    private const double KeptAfterPruning = 0.9;
    private static readonly TimeSpan MarkUsedEvery = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan UnfinishedExpiresAfter = TimeSpan.FromHours(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly object _lock = new();
    private readonly Dictionary<string, int> _filling = new(StringComparer.Ordinal);
    private long? _total;

    public static string FolderNameFor(string comicPath) => Hash(comicPath);

    public void Remove(string comicPath)
    {
        var comicFolder = Path.Combine(folder, FolderNameFor(comicPath));
        lock (_lock)
        {
            if (Directory.Exists(comicFolder)) Directory.Delete(comicFolder, recursive: true);
            _total = null;
        }
    }

    internal FileStream? Open(ComicFileStamp comic, int page, int? width) => Open(PathFor(comic, page, NameOf(width)));

    internal FileStream? OpenNote(ComicFileStamp comic, int page, string note) => Open(PathFor(comic, page, note));

    private FileStream? Open(string path)
    {
        try
        {
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            MarkUsed(path);
            return file;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal bool Contains(ComicFileStamp comic, int page, int? width) => File.Exists(PathFor(comic, page, NameOf(width)));

    internal void Add(ComicFileStamp comic, int page, int? width, byte[] content) => Add(PathFor(comic, page, NameOf(width)), content);

    internal void AddNote(ComicFileStamp comic, int page, string note, byte[] content) => Add(PathFor(comic, page, note), content);

    private void Add(string path, byte[] content)
    {
        var unfinished = $"{path}.{Guid.NewGuid():N}{UnfinishedExtension}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(unfinished, content);
            File.SetLastWriteTimeUtc(unfinished, _time.GetUtcNow().UtcDateTime);
            File.Move(unfinished, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not keep a comic page in {Folder}.", folder);
            TryDelete(unfinished);
            return;
        }

        lock (_lock)
        {
            _total = (_total ?? MeasureOthers(path)) + content.Length;
            if (_total > maxBytes) Prune();
        }
    }

    internal IDisposable KeepWhileFilling(ComicFileStamp comic)
    {
        var name = FolderNameFor(comic.Path);
        lock (_lock) _filling[name] = _filling.GetValueOrDefault(name) + 1;
        return new Filling(this, name);
    }

    private void Prune()
    {
        var files = Files().OrderBy(file => file.LastWriteTimeUtc).ThenBy(file => file.Name, StringComparer.Ordinal).ToList();
        var total = files.Sum(file => file.Length);
        var target = (long)(maxBytes * KeptAfterPruning);
        var now = _time.GetUtcNow().UtcDateTime;
        foreach (var file in files)
        {
            var unfinished = file.Extension == UnfinishedExtension;
            if (unfinished ? now - file.LastWriteTimeUtc < UnfinishedExpiresAfter : total <= target || _filling.ContainsKey(file.Directory!.Name)) continue;
            if (TryDelete(file.FullName)) total -= file.Length;
        }
        foreach (var comic in Directory.EnumerateDirectories(folder))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(comic).Any()) Directory.Delete(comic);
            }
            catch (IOException)
            {
            }
        }
        _total = total;
    }

    private long MeasureOthers(string path) => Files().Where(file => file.FullName != path).Sum(file => file.Length);

    private IEnumerable<FileInfo> Files()
    {
        var root = new DirectoryInfo(folder);
        return root.Exists
            ? root.EnumerateFiles("*", SearchOption.AllDirectories).Where(file => file.Extension is PageExtension or UnfinishedExtension)
            : [];
    }

    private void MarkUsed(string path)
    {
        try
        {
            var now = _time.GetUtcNow().UtcDateTime;
            if (now - File.GetLastWriteTimeUtc(path) > MarkUsedEvery) File.SetLastWriteTimeUtc(path, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string NameOf(int? width) => width?.ToString(CultureInfo.InvariantCulture) ?? "original";

    private string PathFor(ComicFileStamp comic, int page, string name) => Path.Combine(
        folder,
        FolderNameFor(comic.Path),
        $"{comic.Version}-{page.ToString("D5", CultureInfo.InvariantCulture)}-{name}{PageExtension}");

    internal static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];

    private sealed class Filling(ComicPageCache cache, string name) : IDisposable
    {
        public void Dispose()
        {
            lock (cache._lock)
            {
                if (--cache._filling[name] == 0) cache._filling.Remove(name);
            }
        }
    }
}

internal sealed record ComicFileStamp(string Path, long Length, DateTime ModifiedUtc)
{
    public string Version { get; } = ComicPageCache.Hash($"{Length}|{ModifiedUtc.Ticks}")[..16];

    public static ComicFileStamp Of(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new FileNotFoundException("The comic's file is missing.", path);
        return new ComicFileStamp(path, file.Length, file.LastWriteTimeUtc);
    }
}
