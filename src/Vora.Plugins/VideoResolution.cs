using System.Globalization;
using System.Text.RegularExpressions;

namespace Vora.Plugins;

public static partial class VideoResolution
{
    private static readonly int[] DeliverableHeights = [2160, 1440, 1080, 720, 540, 480, 360, 240];
    private static readonly int[] NamedHeights = [4320, 2160, 1440, 1080, 720, 576, 540, 480, 360, 240];

    public static string? InFileName(string filePath)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);
        var match = LinesInFile().Match(name);
        if (!match.Success) match = FourKInFile().Match(name);
        return match.Success ? match.Value.ToLowerInvariant() : null;
    }

    public static bool NamesA3DPicture(string filePath) => ThreeDInFile().IsMatch(Path.GetFileNameWithoutExtension(filePath));

    public static int Height(string? resolution)
    {
        if (string.IsNullOrWhiteSpace(resolution)) return 0;
        if (resolution.Contains("4k", StringComparison.OrdinalIgnoreCase) || resolution.Contains("uhd", StringComparison.OrdinalIgnoreCase)) return 2160;
        if (resolution.Contains("8k", StringComparison.OrdinalIgnoreCase)) return 4320;
        if (resolution.Trim().Equals("sd", StringComparison.OrdinalIgnoreCase)) return 480;
        var match = HeightInLabel().Match(resolution);
        return match.Success ? int.Parse(match.Groups["Height"].Value, CultureInfo.InvariantCulture) : 0;
    }

    public static string Label(int height) => string.Create(CultureInfo.InvariantCulture, $"{height}p");

    public static int Deliverable(int height) => DeliverableHeights.FirstOrDefault(rung => height >= rung, height);

    public static string? OfPicture(int heightClass)
    {
        if (heightClass <= 0) return null;
        if (heightClass < NamedHeights[^1]) return Label(heightClass);
        return Label(NamedHeights.MinBy(named => Math.Abs(named - heightClass)));
    }

    [GeneratedRegex(@"(?<!\d)(480|720|1080|2160)p", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LinesInFile();

    private const string MadeFromFourK = @"(re-?master(ed)?|mastered|restored|scanned|transferred)[\s._-]+(in|at|from)[\s._-]+|\bfrom[\s._-]+((a|the|new)[\s._-]+)*";
    private const string FourKSource = @"[\s._-]+((uhd|digital|film|new)[\s._-]+)*(re-?master|restor(ed|ation)|master|scan(ned)?\b|transfer|di\b)";

    [GeneratedRegex($@"(?<!\d)(?<!{MadeFromFourK})4k(?!{FourKSource})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex FourKInFile();

    [GeneratedRegex(@"(?<![\p{L}\d])(3d|(h|f|half|full)?[-_. ]?sbs|(h|f|half|full)[-_. ]?(ou|tab))(?![\p{L}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex ThreeDInFile();

    [GeneratedRegex(@"(?<Height>\d{3,4})[pi]?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeightInLabel();
}
