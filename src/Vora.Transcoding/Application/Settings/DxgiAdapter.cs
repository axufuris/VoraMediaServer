using System.Globalization;

namespace Vora.Application.Settings;

public static class DxgiAdapter
{
    public const string Prefix = "dxgi:";

    public static string Id(int index) => Prefix + index.ToString(CultureInfo.InvariantCulture);

    public static bool Is(string? device) => IndexOf(device) is not null;

    public static int? IndexOf(string? device) =>
        device is not null
        && device.StartsWith(Prefix, StringComparison.Ordinal)
        && int.TryParse(device.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            ? index
            : null;
}
