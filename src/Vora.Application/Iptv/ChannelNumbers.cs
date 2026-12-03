using System.Globalization;
using System.Text.RegularExpressions;
using Vora.Domain.Entities.Iptv;

namespace Vora.Application.Iptv;

public static partial class ChannelNumbers
{
    public const int MaxLength = 16;

    private static readonly Comparer<string?> NumberOrder = Comparer<string?>.Create(Compare);

    public static string? Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var match = NumberRegex().Match(raw.Trim());
        if (!match.Success) return null;

        var major = int.Parse(match.Groups["major"].Value, NumberStyles.None, CultureInfo.InvariantCulture);
        if (!match.Groups["minor"].Success) return major.ToString(CultureInfo.InvariantCulture);

        var minor = int.Parse(match.Groups["minor"].Value, NumberStyles.None, CultureInfo.InvariantCulture);
        return $"{major.ToString(CultureInfo.InvariantCulture)}.{minor.ToString(CultureInfo.InvariantCulture)}";
    }

    public static int Compare(string? a, string? b)
    {
        var x = Parts(a);
        var y = Parts(b);
        if (x is null) return y is null ? 0 : 1;
        if (y is null) return -1;

        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            var part = x[i].CompareTo(y[i]);
            if (part != 0) return part;
        }
        return x.Length.CompareTo(y.Length);
    }

    public static IEnumerable<IptvChannel> InGuideOrder(this IEnumerable<IptvChannel> channels) =>
        channels
            .OrderBy(c => c.ChannelNumber, NumberOrder)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.ExternalChannelId, StringComparer.Ordinal);

    private static int[]? Parts(string? number)
    {
        if (string.IsNullOrEmpty(number)) return null;

        var pieces = number.Split('.');
        var parts = new int[pieces.Length];
        for (var i = 0; i < pieces.Length; i++)
        {
            if (!int.TryParse(pieces[i], NumberStyles.None, CultureInfo.InvariantCulture, out parts[i])) return null;
        }
        return parts;
    }

    [GeneratedRegex(@"^(?<major>\d{1,5})(?:[.\-](?<minor>\d{1,4}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberRegex();
}
