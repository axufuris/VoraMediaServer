using System.Diagnostics.CodeAnalysis;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Posters;

public static class OverlayAddress
{
    public const string Prefix = "/api/artwork/custom/";
    public const string Marker = "_overlay_";

    public static bool Is([NotNullWhen(true)] string? url) =>
        url != null && url.StartsWith(Prefix, StringComparison.Ordinal) && url.Contains(Marker, StringComparison.Ordinal);

    public static bool IsFor([NotNullWhen(true)] string? url, Guid mediaItemId) =>
        Is(url) && url.StartsWith($"{Prefix}{mediaItemId}{Marker}", StringComparison.Ordinal);

    public static bool IsAnothers([NotNullWhen(true)] string? url, Guid mediaItemId) =>
        Is(url) && !IsFor(url, mediaItemId);

    public static IReadOnlyList<MediaItem> DrawnWith(MediaItem item) =>
        item is TvShow show ? [item, .. show.Seasons] : [item];

    public static IReadOnlySet<string> On(MediaItem item) => On(DrawnWith(item));

    public static IReadOnlySet<string> On(IEnumerable<MediaItem> items) =>
        items
            .SelectMany(drawn => new[] { drawn.PosterUrl, drawn.BackgroundUrl })
            .Where(url => Is(url))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

    public static IReadOnlySet<string> OwnedBy(IEnumerable<string> urls, IEnumerable<MediaItem> items)
    {
        var ids = items.Select(item => item.Id.ToString()).ToHashSet(StringComparer.Ordinal);
        return urls.Where(url => OwnerOf(url) is { } owner && ids.Contains(owner)).ToHashSet(StringComparer.Ordinal);
    }

    private static string? OwnerOf(string url)
    {
        if (!Is(url)) return null;

        var name = url[Prefix.Length..];
        return name[..name.IndexOf(Marker, StringComparison.Ordinal)];
    }
}
