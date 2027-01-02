using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Ico;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Vora.Application.Artwork;
using Vora.Application.Artwork.Collages;
using Vora.Application.Artwork.Drawn;
using Vora.Application.FileSystem;
using Vora.Application.Maintenance;
using Vora.Application.Net;
using Vora.Application.Settings;

namespace Vora.Infrastructure.Artwork;

public class ArtworkThumbnailService : IArtworkThumbnailService
{
    private const string CustomArtworkPrefix = "/api/artwork/custom/";
    private const long MaxCacheBytes = 512L * 1024 * 1024;
    private const int PruneEveryWrites = 250;
    private const string DefaultKindFolder = "posters";
    private const int CollageCoverWidth = 500;
    private const string CollageCoverKind = "poster";

    private static readonly int[] WidthBuckets = { 200, 360, 500, 780, 1280, 1920 };

    private static readonly IReadOnlyDictionary<string, string> KindFolders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["poster"] = "posters",
        ["still"] = "stills",
        ["backdrop"] = "backdrops",
        ["logo"] = "logos",
    };

    // A clear logo is a wordmark on a transparent background; every other kind
    // is photographic, where JPEG is correct and far smaller. JPEG has no alpha
    // channel, and a transparent pixel stored as RGB(0,0,0) turns opaque black
    // when the alpha is dropped — a black rectangle with the title inside it,
    // served as a perfectly healthy 200.
    private const string LogoKind = "logo";
    private const string JpegExtension = ".jpg";
    private const string PngExtension = ".png";

    // Every host an installed artwork provider can hand back a URL on. A host
    // missing here is not a broken image — it is a BLANK one: the thumbnail
    // route 404s, MediaCard falls back to its placeholder, and only pages that
    // render the raw url in an <img> still show the artwork. That is how music
    // artists ended up with placeholder circles in the grid while their own
    // detail page showed the picture: Fanart's host was listed and TheAudioDB's
    // was not, so whichever provider answered decided whether the image appeared.
    private static readonly HashSet<string> AllowedRemoteHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "image.tmdb.org",
        "artworks.thetvdb.com",
        "assets.fanart.tv",
        "www.theaudiodb.com",
        "r2.theaudiodb.com",
        "coverartarchive.org",
        "covers.openlibrary.org",
        "archive.org",
        "s4.anilist.co",
    };

    private static int _writeCount;

    private const int ConcurrentRemoteImageFetches = 8;
    private const int MaxRememberedFailures = 5_000;
    internal static readonly TimeSpan FailedRemoteImageRetryAfter = TimeSpan.FromMinutes(15);

    private readonly SemaphoreSlim _remoteImageFetches = new(ConcurrentRemoteImageFetches);
    private readonly ConcurrentDictionary<string, DateTime> _failedRemoteImages = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;

    private readonly ISafeImageDownloader _downloader;
    private readonly IRemoteImageRegistry _remoteImages;
    private readonly ILocalArtworkLocator _localArtwork;
    private readonly IVoraPosterCatalog _posters;
    private readonly IDrawnCovers _drawnCovers;
    private readonly ICoverCollages _collages;
    private readonly ILogger<ArtworkThumbnailService> _logger;
    private readonly string _customArtworkPath;
    private readonly string _cacheRoot;

    public ArtworkThumbnailService(
        ISafeImageDownloader downloader,
        IRemoteImageRegistry remoteImages,
        IOptions<StoragePathsOptions> storagePaths,
        ILogger<ArtworkThumbnailService> logger,
        ILocalArtworkLocator localArtwork,
        IVoraPosterCatalog posters,
        IDrawnCovers drawnCovers,
        ICoverCollages collages,
        TimeProvider? time = null)
    {
        _downloader = downloader;
        _remoteImages = remoteImages;
        _localArtwork = localArtwork;
        _posters = posters;
        _drawnCovers = drawnCovers;
        _collages = collages;
        _logger = logger;
        _time = time ?? TimeProvider.System;

        _customArtworkPath = StorageRoots.CustomArtwork(storagePaths.Value);

        _cacheRoot = Path.Combine(_customArtworkPath, AppStorageFolders.ImageCacheFolderName);
        foreach (var folder in KindFolders.Values.Distinct())
        {
            Directory.CreateDirectory(Path.Combine(_cacheRoot, folder));
        }
    }

    public async Task<string?> GetOrCreateThumbnailAsync(string src, int width, string kind, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(src)) return null;

        var kindDir = Path.Combine(_cacheRoot, ResolveKindFolder(kind));
        var keepAlpha = IsTransparentKind(kind);
        var drawnCover = DrawnCoverAddress.Is(src) ? await _drawnCovers.FindAsync(src, cancellationToken) : null;
        if (drawnCover == null && DrawnCoverAddress.Is(src)) return null;
        var collage = CoverCollageAddress.Is(src) ? await FindCollageAsync(src, cancellationToken) : null;
        if (collage == null && CoverCollageAddress.Is(src)) return null;

        var cacheFile = Path.Combine(kindDir, CacheKey(drawnCover?.CacheKey ?? collage?.CacheKey ?? src, width) + CacheExtension(kind));
        if (File.Exists(cacheFile)) return cacheFile;

        var fromThirdPartyHost = _remoteImages.IsKnown(src);
        if (fromThirdPartyHost && FailedRecently(src)) return null;

        byte[]? sourceBytes;
        try
        {
            sourceBytes = drawnCover != null ? DrawnCoverArtist.Draw(drawnCover)
                : collage != null
                ? CoverCollageArtist.Draw(collage.IsSquare, await Task.WhenAll(collage.CoverFiles.Select(file => File.ReadAllBytesAsync(file, cancellationToken))))
                : fromThirdPartyHost
                ? await LoadThirdPartyImageAsync(src, cancellationToken)
                : await LoadSourceAsync(ResolveDownloadSource(src, width), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            if (fromThirdPartyHost) RememberFailure(src);
            _logger.LogWarning(ex, "Thumbnail source fetch failed for {Src}.", src);
            return null;
        }

        if (sourceBytes == null || sourceBytes.Length == 0) return null;

        try
        {
            using var image = LargestFrame(Image.Load<Rgba32>(sourceBytes));
            if (image.Width > width)
            {
                image.Mutate(x => x.Resize(new ResizeOptions
                {
                    Size = new Size(width, 0),
                    Mode = ResizeMode.Max,
                    Sampler = KnownResamplers.Lanczos3
                }));
            }

            Directory.CreateDirectory(kindDir);
            var tempFile = cacheFile + "." + Guid.NewGuid().ToString("N") + ".tmp";

            if (keepAlpha)
            {
                // The image is already Rgba32, so the default encoder keeps the
                // alpha channel. A JPEG encoder here would flatten it.
                await image.SaveAsPngAsync(tempFile, cancellationToken);
            }
            else
            {
                await image.SaveAsJpegAsync(tempFile, new JpegEncoder { Quality = 82 }, cancellationToken);
            }

            File.Move(tempFile, cacheFile, overwrite: true);
        }
        catch (Exception ex)
        {
            if (fromThirdPartyHost) RememberFailure(src);
            _logger.LogWarning(ex, "Thumbnail resize failed for {Src}.", src);
            return null;
        }

        if (Interlocked.Increment(ref _writeCount) % PruneEveryWrites == 0)
        {
            _ = Task.Run(PruneCache);
        }

        return File.Exists(cacheFile) ? cacheFile : null;
    }

    private async Task<ReadyCollage?> FindCollageAsync(string src, CancellationToken cancellationToken)
    {
        var collage = await _collages.FindAsync(src, cancellationToken);
        if (collage == null) return null;

        var covers = new List<string>();
        var files = new List<string>();
        foreach (var cover in collage.Covers)
        {
            var file = await GetOrCreateThumbnailAsync(cover, CollageCoverWidth, CollageCoverKind, cancellationToken);
            if (file == null) continue;
            covers.Add(cover);
            files.Add(file);
        }
        return files.Count == 0 ? null : new ReadyCollage(collage.IsSquare, files, (collage with { Covers = covers }).CacheKey);
    }

    private sealed record ReadyCollage(bool IsSquare, IReadOnlyList<string> CoverFiles, string CacheKey);

    // A thumbnail is one still picture. A favicon (.ico) holds the same picture
    // at several sizes, usually smallest first; ImageSharp decodes each into a
    // frame the size of the largest, with a smaller icon in its top-left
    // corner, so the frame to keep is the one whose icon was largest. Any other
    // multi-frame image (an animated GIF) keeps its first frame. Saving every
    // frame would write an animated PNG led by a 16 px icon in a corner.
    internal static Image<Rgba32> LargestFrame(Image<Rgba32> image)
    {
        if (image.Frames.Count <= 1) return image;

        var best = 0;
        if (image.Metadata.DecodedImageFormat == IcoFormat.Instance)
        {
            var bestSide = -1;
            for (var i = 0; i < image.Frames.Count; i++)
            {
                var icon = image.Frames[i].Metadata.GetFormatMetadata(IcoFormat.Instance);
                var side = Math.Min(IconSide(icon.EncodingWidth), IconSide(icon.EncodingHeight));
                if (side > bestSide)
                {
                    best = i;
                    bestSide = side;
                }
            }
        }

        var still = image.Frames.CloneFrame(best);
        image.Dispose();
        return still;
    }

    // An icon entry's side: the format writes 256 px as 0; unknown counts as nothing.
    private static int IconSide(byte? encoded) => encoded switch
    {
        null => 0,
        0 => 256,
        var side => side.Value
    };

    // Removing one source costs 4 kind folders x 6 width buckets x 2 extensions
    // = 48 File.Exists calls, nearly all of them misses. Done per source while
    // sweeping a library that is thousands of items, those stats dominate — and
    // on a container bind-mount each one is a round trip, not a memory lookup.
    //
    // Listing each kind folder ONCE and testing membership turns that into four
    // directory reads plus hash lookups, whatever the number of sources.
    public void RemoveThumbnailsForSources(IEnumerable<string?> sources, CancellationToken cancellationToken = default)
    {
        var distinct = sources
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (distinct.Count == 0) return;

        foreach (var folder in KindFolders.Values.Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var kindDir = Path.Combine(_cacheRoot, folder);

            HashSet<string> present;
            try
            {
                if (!Directory.Exists(kindDir)) continue;
                present = new HashSet<string>(
                    Directory.EnumerateFiles(kindDir).Select(Path.GetFileName)!,
                    StringComparer.Ordinal);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not list cached thumbnails in {Directory}; leaving them in place.", kindDir);
                continue;
            }

            if (present.Count == 0) continue;

            foreach (var src in distinct)
            {
                cancellationToken.ThrowIfCancellationRequested();

                foreach (var width in WidthBuckets)
                {
                    foreach (var extension in new[] { JpegExtension, PngExtension })
                    {
                        var fileName = CacheKey(src!, width) + extension;
                        if (!present.Contains(fileName)) continue;

                        try { File.Delete(Path.Combine(kindDir, fileName)); }
                        catch (Exception ex) { _logger.LogWarning(ex, "Failed to remove cached thumbnail {Path}.", Path.Combine(kindDir, fileName)); }
                    }
                }
            }
        }
    }

    public void RemoveThumbnailsForSource(string? src)
    {
        if (string.IsNullOrWhiteSpace(src)) return;

        foreach (var folder in KindFolders.Values.Distinct())
        {
            var kindDir = Path.Combine(_cacheRoot, folder);
            foreach (var width in WidthBuckets)
            {
                foreach (var extension in new[] { JpegExtension, PngExtension })
                {
                    var cacheFile = Path.Combine(kindDir, CacheKey(src, width) + extension);
                    if (!File.Exists(cacheFile)) continue;
                    try { File.Delete(cacheFile); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Failed to remove cached thumbnail {Path}.", cacheFile); }
                }
            }
        }
    }

    private static bool IsTransparentKind(string? kind) =>
        string.Equals(kind, LogoKind, StringComparison.OrdinalIgnoreCase);

    private static string CacheExtension(string? kind) =>
        IsTransparentKind(kind) ? PngExtension : JpegExtension;

    private static string ResolveKindFolder(string? kind)
    {
        if (!string.IsNullOrWhiteSpace(kind) && KindFolders.TryGetValue(kind, out var folder)) return folder;
        return DefaultKindFolder;
    }

    private static readonly Regex TmdbSizeSegment = new(@"(https?://image\.tmdb\.org/t/p/)[wh]\d+(/)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TmdbOriginalSegment = new(@"(https?://image\.tmdb\.org/t/p/)original(/)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly int[] TmdbWidths = [300, 500, 780, 1280];

    // For the large (hero) bucket, pull TMDB's full-resolution "original" backdrop
    // rather than the stored w1280, so the downscale to the bucket stays sharp on
    // wide screens. Smaller buckets download the smallest TMDB size that still
    // covers them: an "original" logo can be a 12 MB PNG, over the downloader's
    // cap, while its w780 is 200 KB. The cache key still uses the requested
    // `src`, so nothing else needs to know about either swap.
    internal static string ResolveDownloadSource(string src, int width)
    {
        if (width > TmdbWidths[^1]) return TmdbSizeSegment.Replace(src, "$1original$2");
        return TmdbOriginalSegment.Replace(src, $"$1w{TmdbWidths.First(size => size >= width)}$2");
    }

    private async Task<byte[]?> LoadSourceAsync(string src, CancellationToken cancellationToken)
    {
        if (src.StartsWith(CustomArtworkPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var fileName = src.Substring(CustomArtworkPrefix.Length);
            var localPath = SafePathResolver.ResolveContainedFilePath(_customArtworkPath, fileName);
            if (localPath == null || !File.Exists(localPath)) return null;
            return await File.ReadAllBytesAsync(localPath, cancellationToken);
        }

        if (VoraPosterAddress.Is(src))
        {
            var posterPath = _posters.Find(src)?.FilePath;
            if (posterPath == null || !File.Exists(posterPath)) return null;
            return await File.ReadAllBytesAsync(posterPath, cancellationToken);
        }

        if (LocalArtworkAddress.Is(src))
        {
            var mediaFolderPath = await _localArtwork.ResolveAsync(src);
            if (mediaFolderPath == null || !File.Exists(mediaFolderPath)) return null;
            return await File.ReadAllBytesAsync(mediaFolderPath, cancellationToken);
        }

        if (Uri.TryCreate(src, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            if (AllowedRemoteHosts.Contains(uri.Host))
            {
                return await _downloader.DownloadAsync(src, cancellationToken);
            }

            // Rejection is otherwise indistinguishable from "this item has no
            // artwork" — the card just shows its placeholder. Say which host was
            // refused, so adding a provider whose CDN is not listed is a line in
            // the log rather than a blank tile nobody can account for.
            _logger.LogWarning(
                "Not serving a thumbnail for {Source}: host '{Host}' is not an allowed artwork source, so the image will render as a placeholder.",
                src, uri.Host);
        }

        return null;
    }

    private async Task<byte[]?> LoadThirdPartyImageAsync(string src, CancellationToken cancellationToken)
    {
        await _remoteImageFetches.WaitAsync(cancellationToken);
        try
        {
            return await _downloader.DownloadAsync(src, cancellationToken);
        }
        finally
        {
            _remoteImageFetches.Release();
        }
    }

    private bool FailedRecently(string src) =>
        _failedRemoteImages.TryGetValue(src, out var failedAt)
        && _time.GetUtcNow().UtcDateTime - failedAt < FailedRemoteImageRetryAfter;

    private void RememberFailure(string src)
    {
        if (_failedRemoteImages.Count >= MaxRememberedFailures) _failedRemoteImages.Clear();
        _failedRemoteImages[src] = _time.GetUtcNow().UtcDateTime;
    }

    internal static string CacheKey(string src, int width)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{src}|{width}"));
        return Convert.ToHexString(bytes);
    }

    private void PruneCache()
    {
        try
        {
            var root = new DirectoryInfo(_cacheRoot);
            if (!root.Exists) return;

            var files = root.GetFiles("*.jpg", SearchOption.AllDirectories)
                .Concat(root.GetFiles("*.png", SearchOption.AllDirectories))
                .ToArray();
            long total = files.Sum(f => f.Length);
            if (total <= MaxCacheBytes) return;

            var target = (long)(MaxCacheBytes * 0.8);
            foreach (var file in files.OrderBy(f => f.LastWriteTimeUtc))
            {
                if (total <= target) break;
                try { total -= file.Length; file.Delete(); }
                catch { }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Thumbnail cache prune failed.");
        }
    }
}
