using Vora.Application.Settings;

namespace Vora.Application.Subtitles;

// Where downloaded subtitles live. This path was added after most servers were
// already deployed, so it cannot assume an admin has set it: falling back to
// AppContext.BaseDirectory puts it at /app/subtitles inside the container, which
// is part of the read-only image and not one of the writable mounts.
//
// So an unset value is resolved beside a path the deployment already configures
// and already persists — every compose file mounts one of these under the data
// volume. That makes the feature work on an existing server with no compose
// change, which is the only way an added path is ever safe.
public static class SubtitleStorePath
{
    public const string DirectoryName = "subtitles";

    private static readonly int TrackDepth = TrackSegments(Guid.Empty, Guid.Empty).Length;

    // Everything downloaded for one item shares a directory, which is what makes
    // deleting the item a single directory removal.
    public static string ItemDirectory(StoragePathsOptions paths, Guid mediaItemId) =>
        Path.Combine([Resolve(paths), .. ItemSegments(mediaItemId)]);

    public static string TrackFile(StoragePathsOptions paths, Guid mediaItemId, Guid trackId) =>
        Path.Combine([Resolve(paths), .. TrackSegments(mediaItemId, trackId)]);

    public static string[]? TrackSegmentsOf(string path)
    {
        var parts = path.Split('/', '\\');
        if (parts.Length < TrackDepth) return null;

        var tail = parts[^TrackDepth..];
        if (!Guid.TryParseExact(tail[^2], "N", out var mediaItemId)) return null;
        if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(tail[^1]), "N", out var trackId)) return null;

        var expected = TrackSegments(mediaItemId, trackId);
        return expected.SequenceEqual(tail, StringComparer.Ordinal) ? expected : null;
    }

    private static string[] ItemSegments(Guid mediaItemId)
    {
        var item = mediaItemId.ToString("N");
        return [item[..2], item];
    }

    private static string[] TrackSegments(Guid mediaItemId, Guid trackId) =>
        [.. ItemSegments(mediaItemId), $"{trackId:N}.vtt"];

    public static string Resolve(StoragePathsOptions paths) => Resolve(paths, AppContext.BaseDirectory);

    internal static string Resolve(StoragePathsOptions paths, string appFolder)
    {
        if (!string.IsNullOrWhiteSpace(paths.Subtitles)) return paths.Subtitles!;

        var dataRoot = FirstConfiguredParent(paths.VideoThumbnails, paths.CustomArtwork, paths.Backups, paths.Logs, paths.Metadata);

        return Path.Combine(dataRoot ?? StorageRoots.DataFolder(paths, appFolder), DirectoryName);
    }

    private static string? FirstConfiguredParent(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;

            var parent = Path.GetDirectoryName(candidate.TrimEnd('/', '\\'));
            if (!string.IsNullOrWhiteSpace(parent)) return parent;
        }

        return null;
    }
}
