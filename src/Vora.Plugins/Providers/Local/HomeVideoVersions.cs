using System.Globalization;
using System.Text.RegularExpressions;

namespace Vora.Plugins.Providers.Local;

public sealed record HomeVideoFile(string Path, TimeSpan? Length = null, int PictureHeight = 0);

public sealed partial class HomeVideoVersions(IReadOnlyList<string> libraryFolders)
{
    private readonly Dictionary<string, Name> _names = new(StringComparer.Ordinal);

    private sealed record Name(string File, string Folders, string FoldersInLibrary, string Root, string? Resolution, bool IsDescriptive);

    public bool AreNamedAlike(HomeVideoFile one, HomeVideoFile other) =>
        HowAlike(one, other) != Likeness.None;

    public bool AreTheSameVideo(HomeVideoFile one, HomeVideoFile other) =>
        HowAlike(one, other) switch
        {
            Likeness.NamedByResolution => LastAsLong(one, other),
            Likeness.NeedsAnotherPictureSize => LastAsLong(one, other) && DifferInPictureSize(one, other),
            _ => false
        };

    public static string FileKey(string filePath) => Comparable(Path.GetFileNameWithoutExtension(LastSegment(filePath)), isFolder: false).Text;

    public static string TitleWithoutResolution(string title)
    {
        var stripped = Strip(title).Trim(' ', '.', '_', '-');
        return stripped.Length == 0 ? title : stripped;
    }

    private enum Likeness
    {
        None,
        NamedByResolution,
        NeedsAnotherPictureSize
    }

    private Likeness HowAlike(HomeVideoFile one, HomeVideoFile other)
    {
        var a = NameOf(one.Path);
        var b = NameOf(other.Path);
        if (a.File != b.File) return Likeness.None;

        if (a.Folders == b.Folders && a.Resolution != b.Resolution)
        {
            return a.IsDescriptive ? Likeness.NamedByResolution : Likeness.NeedsAnotherPictureSize;
        }

        var inTheSamePlaceOfTwoFolders = a.Root != b.Root && a.FoldersInLibrary == b.FoldersInLibrary;
        return inTheSamePlaceOfTwoFolders && a.IsDescriptive ? Likeness.NeedsAnotherPictureSize : Likeness.None;
    }

    private static bool LastAsLong(HomeVideoFile one, HomeVideoFile other)
    {
        if (one.Length is not { } a || other.Length is not { } b || a <= TimeSpan.Zero || b <= TimeSpan.Zero) return false;
        var tolerated = Math.Clamp(Math.Min(a.TotalSeconds, b.TotalSeconds) / 100, 0.25, 1);
        return Math.Abs((a - b).TotalSeconds) <= tolerated;
    }

    private static bool DifferInPictureSize(HomeVideoFile one, HomeVideoFile other) =>
        one.PictureHeight > 0 && other.PictureHeight > 0 && one.PictureHeight != other.PictureHeight;

    private Name NameOf(string filePath)
    {
        if (!_names.TryGetValue(filePath, out var name)) _names[filePath] = name = Read(filePath);
        return name;
    }

    private Name Read(string filePath)
    {
        var path = Slashed(filePath);
        var root = libraryFolders
            .Select(folder => Slashed(folder).TrimEnd('/'))
            .Where(folder => path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
            .MaxBy(folder => folder.Length) ?? string.Empty;

        var file = Comparable(Path.GetFileNameWithoutExtension(LastSegment(path)), isFolder: false);
        var above = Folders(root);
        var inside = Folders(FolderOf(path[root.Length..]));
        var resolution = file.Resolution ?? inside.Resolution ?? above.Resolution;

        return new Name(file.Text, Joined(above.Names.Concat(inside.Names)), Joined(inside.Names), root.ToLowerInvariant(), resolution, IsDescriptive(file.Text));
    }

    private static (List<string> Names, string? Resolution) Folders(string path)
    {
        var folders = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(name => Comparable(name, isFolder: true)).ToList();
        return (folders.Select(f => f.Text).Where(rest => rest.Length > 0).ToList(), folders.LastOrDefault(f => f.Resolution != null).Resolution);
    }

    private static (string Text, string? Resolution) Comparable(string name, bool isFolder)
    {
        if (isFolder && BareHeight().IsMatch(name)) return (string.Empty, name.Trim());

        var named = Resolution().Matches(name).LastOrDefault();
        var rest = Separators().Replace(Strip(name), " ").Trim().ToLowerInvariant();
        return (rest, named == null ? null : Canonical(named.Groups["Resolution"]));
    }

    private static string Strip(string name) => Resolution().Replace(BracketedResolution().Replace(name, string.Empty), string.Empty);

    private static string Canonical(Group resolution)
    {
        var text = Separators().Replace(resolution.Value, string.Empty).ToLowerInvariant();
        if (text.Contains('x')) return text[(text.IndexOf('x') + 1)..];
        if (text.StartsWith("4k", StringComparison.Ordinal) || text is "uhd" or "ultrahd") return "2160";
        if (text.StartsWith("8k", StringComparison.Ordinal)) return "4320";
        if (text is "fhd" or "fullhd") return "1080";
        if (text is "qhd") return "1440";
        return LeadingNumber().Match(text) is { Success: true } height ? int.Parse(height.Value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) : text;
    }

    private static bool IsDescriptive(string name) =>
        Words().Matches(name).Any(word => !CameraWords.Contains(word.Value));

    private static string Joined(IEnumerable<string> names) => string.Join('/', names);

    private static string Slashed(string path) => path.Replace('\\', '/');

    private static string LastSegment(string path) => path[(Slashed(path).LastIndexOf('/') + 1)..];

    private static string FolderOf(string path) => path.LastIndexOf('/') is > 0 and var end ? path[..end] : string.Empty;

    private static readonly HashSet<string> CameraWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "img", "image", "mov", "mvi", "dsc", "dscn", "dscf", "vid", "pxl", "gopr", "dji", "sam", "cimg", "clip", "video", "movie", "film", "trim",
        "untitled", "new", "screen", "recording", "record", "rec", "cam", "camera", "whatsapp", "scene", "part", "title", "track", "chapter",
        "file", "sequence", "export", "edit", "edited", "copy", "capture", "tape", "disc", "disk"
    };

    private const string FrameRate = @"(?:(?:24|25|30|50|60|120)(?:fps)?)?";
    private const string ResolutionWord =
        $@"(?<![\p{{L}}\d])(?<Resolution>(?:4320|2160|1440|1080|720|576|540|480|360|240)[pi]{FrameRate}|[48]k{FrameRate}|(?:full|ultra)[ ._-]?hd|[ufq]hd|\d{{3,4}}x\d{{3,4}}|(?:hd|sd)(?![ ._-]*(?:card|drive|disk)))(?![\p{{L}}\d])";

    [GeneratedRegex(@"[\s._-]*" + ResolutionWord, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Resolution();

    [GeneratedRegex(@"[\s._-]*[\(\[\{]\s*" + ResolutionWord + @"\s*[\)\]\}]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BracketedResolution();

    [GeneratedRegex(@"^\s*(?:4320|2160|1440|1080|720|576|540|480|360|240)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex BareHeight();

    [GeneratedRegex(@"[\s._-]+", RegexOptions.CultureInvariant)]
    private static partial Regex Separators();

    [GeneratedRegex(@"^\d+", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingNumber();

    [GeneratedRegex(@"\p{Lo}+|\p{L}{3,}", RegexOptions.CultureInvariant)]
    private static partial Regex Words();
}
