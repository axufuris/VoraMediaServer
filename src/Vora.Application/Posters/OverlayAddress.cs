using System.Diagnostics.CodeAnalysis;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Posters;

public static class OverlayAddress
{
    public const string Prefix = "/api/artwork/custom/";
    public const string Marker = "_overlay_";

    public static bool Is([NotNullWhen(true)] string? url) =>
        url != null && url.StartsWith(Prefix, StringComparison.Ordinal) && url.Contains(Marker, StringComparison.Ordinal);

    public static IReadOnlySet<string> On(MediaItem item) =>
        (item is TvShow show ? show.Seasons.Prepend<MediaItem>(item) : [item])
            .SelectMany(drawn => new[] { drawn.PosterUrl, drawn.BackgroundUrl })
            .Where(url => Is(url))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

    public static IReadOnlyList<string> NoLongerOn(IReadOnlySet<string> before, MediaItem item)
    {
        var after = On(item);
        return before.Where(url => !after.Contains(url)).ToList();
    }
}
