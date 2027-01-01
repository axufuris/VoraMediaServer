using System.Text.RegularExpressions;

namespace Vora.Application.Books.Scanning;

public sealed record AudiobookUnit(string Root, string Folder, IReadOnlyList<string> Files)
{
    public string Label => Folder == Root ? Path.GetFileNameWithoutExtension(Files[0]) : Path.GetFileName(Folder);
}

public static partial class AudiobookFolders
{
    public static string BookFolder(string root, string filePath)
    {
        var folder = Path.GetDirectoryName(filePath) ?? root;
        while (!SamePath(folder, root) && DiscNumber(Path.GetFileName(folder)) != null && Path.GetDirectoryName(folder) is { } parent)
        {
            folder = parent;
        }
        return folder;
    }

    public static int? DiscNumber(string? folderName)
    {
        var match = DiscFolder().Match(folderName ?? string.Empty);
        return match.Success && int.TryParse(match.Groups["Number"].Value, out var number) ? number : null;
    }

    public static int DiscOf(string root, string filePath)
    {
        var folder = Path.GetDirectoryName(filePath) ?? root;
        return SamePath(folder, root) ? 0 : DiscNumber(Path.GetFileName(folder)) ?? 0;
    }

    public static List<AudiobookUnit> Group(string root, IEnumerable<string> files) =>
        files
            .GroupBy(file => BookFolder(root, file), StringComparer.Ordinal)
            .SelectMany(folder => SplitFolder(root, folder.Key, [.. folder]))
            .ToList();

    private static IEnumerable<AudiobookUnit> SplitFolder(string root, string folder, List<string> files)
    {
        var ordered = files
            .OrderBy(file => DiscOf(root, file))
            .ThenBy(file => Path.GetFileName(file), NaturalNameComparer.Instance)
            .ToList();
        if (ordered.Count == 1) return [new AudiobookUnit(root, folder, ordered)];

        var holdsSeveralBooks = HoldsSeveralBooks(root, folder, ordered);
        var wholeBooks = ordered.Where(IsWholeBookFormat).ToList();
        if (!holdsSeveralBooks && wholeBooks.Count == 1)
        {
            return [new AudiobookUnit(root, folder, wholeBooks), new AudiobookUnit(root, folder, ordered.Except(wholeBooks).ToList())];
        }
        if (!holdsSeveralBooks) return [new AudiobookUnit(root, folder, ordered)];

        return ordered
            .GroupBy(file => Stem(file), StringComparer.Ordinal)
            .Select(book => new AudiobookUnit(root, folder, [.. book]));
    }

    private static bool HoldsSeveralBooks(string root, string folder, List<string> files)
    {
        if (files.Any(file => DiscOf(root, file) > 0)) return false;
        if (files.Select(Stem).Distinct(StringComparer.Ordinal).Count() == 1) return false;
        if (SamePath(folder, root)) return true;
        if (!files.All(IsWholeBookFormat)) return false;

        var insideAnAuthorFolder = SamePath(Path.GetDirectoryName(folder) ?? root, root);
        return insideAnAuthorFolder || !files.All(file => LeadingNumber().IsMatch(Path.GetFileNameWithoutExtension(file)));
    }

    private static bool IsWholeBookFormat(string file) =>
        Path.GetExtension(file).ToLowerInvariant() is ".m4b" or ".m4a";

    private static string Stem(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var stem = PartMarker().Replace(name, string.Empty);
        stem = LeadingNumber().Replace(stem, string.Empty);
        return BookNames.Key(TrailingNumber().Replace(stem, string.Empty));
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(left.TrimEnd('/', '\\'), right.TrimEnd('/', '\\'), StringComparison.Ordinal);

    [GeneratedRegex(@"^(?:cd|dis[ck]|part)\s*[-_#]?\s*(?<Number>\d{1,3})(?:\s*(?:of|-)\s*\d{1,3})?$", RegexOptions.IgnoreCase)]
    private static partial Regex DiscFolder();

    [GeneratedRegex(@"[\s._\-(\[]*(?:\b(?:part|pt|cd|dis[ck]|track|chapter|ch)\b[\s._-]*\d{1,4}|\d{1,4}\s*of\s*\d{1,4})(?:\s*of\s*\d{1,4})?[\s)\]]*", RegexOptions.IgnoreCase)]
    private static partial Regex PartMarker();

    [GeneratedRegex(@"^\s*\d{1,4}(?=$|[\s._-])[\s._-]*")]
    private static partial Regex LeadingNumber();

    [GeneratedRegex(@"[\s._\-(\[]+\d{1,3}[\s)\]]*$")]
    private static partial Regex TrailingNumber();
}
