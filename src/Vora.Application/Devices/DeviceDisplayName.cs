using System.Text.RegularExpressions;

namespace Vora.Application.Devices;

public static partial class DeviceDisplayName
{
    private const string Roku = "Roku";
    private const string FireTv = "Fire TV";

    public static string? For(string? name, string? deviceType = null)
    {
        var sent = name?.Trim();
        if (string.IsNullOrEmpty(sent)) return null;

        if (AppleModel().Match(sent) is { Success: true } apple) return Apple(apple.Groups["kind"].Value, apple.Groups["model"].Value) ?? sent;
        if (FireTvModel().Match(sent) is { Success: true } fire) return Fire(fire.Groups["brand"].Value, fire.Groups["model"].Value);
        if (FireTabletModel().Match(sent) is { Success: true } tablet) return $"Amazon Fire tablet ({tablet.Groups["model"].Value})";
        if (SamsungModel().Match(sent) is { Success: true } samsung) return Samsung(samsung.Groups["model"].Value);
        if (string.Equals(deviceType, Roku, StringComparison.OrdinalIgnoreCase)) return RokuName(sent);
        return WithoutRepeatedBrand(sent);
    }

    private static string RokuName(string sent)
    {
        if (sent.Contains(Roku, StringComparison.OrdinalIgnoreCase)) return sent;
        var brand = RokuTvBrand(sent);
        if (brand != null) return $"{brand} Roku TV ({sent})";
        return ScreenSizeFirst().IsMatch(sent) ? $"Roku TV ({sent})" : $"Roku ({sent})";
    }

    private static string? RokuTvBrand(string model)
    {
        if (HisenseRokuTv().IsMatch(model)) return "Hisense";
        if (TclRokuTv().IsMatch(model)) return "TCL";
        if (PhilipsTv().IsMatch(model)) return "Philips";
        if (model.StartsWith("NS-", StringComparison.OrdinalIgnoreCase)) return "Insignia";
        return model.StartsWith("LC-", StringComparison.OrdinalIgnoreCase) ? "Sharp" : null;
    }

    private static string? Apple(string kind, string model)
    {
        if (kind == "Mac") return kind;
        return DeviceModelNames.Apple.GetValueOrDefault(model);
    }

    private static string Fire(string brand, string model)
    {
        var isAmazon = brand.Length == 0 || brand.Equals("Amazon", StringComparison.OrdinalIgnoreCase);
        if (isAmazon) return DeviceModelNames.FireTv.GetValueOrDefault(model) ?? $"Amazon {FireTv} ({model})";
        return $"{brand} {FireTv} ({model})";
    }

    private static string Samsung(string model) =>
        model[3] is 'T' or 'X' or 'P' ? $"Samsung Galaxy Tab ({model})" : $"Samsung Galaxy ({model})";

    private static string WithoutRepeatedBrand(string sent)
    {
        var space = sent.IndexOf(' ');
        if (space <= 0) return sent;
        var brand = sent[..(space + 1)];
        var rest = sent[(space + 1)..];
        return rest.StartsWith(brand, StringComparison.OrdinalIgnoreCase) ? rest : sent;
    }

    [GeneratedRegex(@"^(?<kind>iPhone|iPad|Mac|Apple TV) \((?<model>[A-Za-z0-9_]+(,[0-9]+)?)\)$")]
    private static partial Regex AppleModel();

    [GeneratedRegex(@"^(?<brand>.*?)\s*\b(?<model>AFT[A-Z0-9]{1,12})$")]
    private static partial Regex FireTvModel();

    [GeneratedRegex(@"^(Amazon )?(?<model>KF[A-Z]{3,8})$")]
    private static partial Regex FireTabletModel();

    [GeneratedRegex(@"^samsung (?<model>SM-[A-Z][A-Z0-9/-]{2,16})$", RegexOptions.IgnoreCase)]
    private static partial Regex SamsungModel();

    [GeneratedRegex(@"^\d{2,3}[SRQC]\d{1,3}[A-Z]{0,3}$", RegexOptions.IgnoreCase)]
    private static partial Regex TclRokuTv();

    [GeneratedRegex(@"^\d{2,3}(R\d{1,2}[A-Z]{1,2}\d{0,2}|H\d{1,2}[A-Z]\d{0,2}|A\d{1,2}[A-Z]{1,3})$", RegexOptions.IgnoreCase)]
    private static partial Regex HisenseRokuTv();

    [GeneratedRegex(@"^\d{2,3}P[FU]L", RegexOptions.IgnoreCase)]
    private static partial Regex PhilipsTv();

    [GeneratedRegex(@"^[1-9]\d[A-Z]", RegexOptions.IgnoreCase)]
    private static partial Regex ScreenSizeFirst();
}
