using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Settings;

namespace Vora.Application.Comics.Text;

public interface IComicTextStore
{
    string FingerprintOf(string path);
    IReadOnlyList<ComicTextRegion>? Find(string path, int page);
    IReadOnlySet<int> PagesRead(string path);
    void Keep(string path, int page, IReadOnlyList<ComicTextRegion> regions);
}

public sealed class ComicTextStore(IOptions<StoragePathsOptions> paths) : IComicTextStore
{
    public const int Version = 1;
    public const string FolderName = "comics";
    public const string Extension = ".json.gz";
    private const int RememberedComics = 256;

    private readonly Lock _gate = new();
    private readonly ConcurrentDictionary<string, (ComicFileStamp Stamp, string Fingerprint)> _fingerprints = new(StringComparer.Ordinal);

    public string FingerprintOf(string path)
    {
        var stamp = ComicFileStamp.Of(path);
        if (_fingerprints.TryGetValue(path, out var known) && known.Stamp == stamp) return known.Fingerprint;

        var fingerprint = BookFingerprint.Of(path);
        if (_fingerprints.Count >= RememberedComics) _fingerprints.Clear();
        _fingerprints[path] = (stamp, fingerprint);
        return fingerprint;
    }

    public IReadOnlyList<ComicTextRegion>? Find(string path, int page) => Read(FingerprintOf(path)).GetValueOrDefault(page);

    public IReadOnlySet<int> PagesRead(string path) => Read(FingerprintOf(path)).Keys.ToHashSet();

    public void Keep(string path, int page, IReadOnlyList<ComicTextRegion> regions)
    {
        var fingerprint = FingerprintOf(path);
        lock (_gate)
        {
            var pages = Read(fingerprint);
            pages[page] = [.. regions];
            ReadAlongFiles.Write(FileOf(fingerprint), new KeptText(Version, pages));
        }
    }

    private Dictionary<int, List<ComicTextRegion>> Read(string fingerprint)
    {
        lock (_gate)
        {
            return ReadAlongFiles.Read<KeptText>(FileOf(fingerprint)) is { Version: Version, Pages: { } pages } ? pages : [];
        }
    }

    private string FileOf(string fingerprint) => Path.Combine(StorageRoots.ReadAlong(paths.Value), FolderName, fingerprint + Extension);

    private sealed record KeptText(int Version, Dictionary<int, List<ComicTextRegion>>? Pages);
}
