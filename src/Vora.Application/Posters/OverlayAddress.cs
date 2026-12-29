using System.Diagnostics.CodeAnalysis;

namespace Vora.Application.Posters;

public static class OverlayAddress
{
    public const string Prefix = "/api/artwork/custom/";
    public const string Marker = "_overlay_";

    public static bool Is([NotNullWhen(true)] string? url) =>
        url != null && url.StartsWith(Prefix, StringComparison.Ordinal) && url.Contains(Marker, StringComparison.Ordinal);
}
