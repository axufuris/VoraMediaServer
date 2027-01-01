using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Vora.Application.Comics.Names;

public static partial class ComicFileNames
{
    private const int LongestPath = 1_024;
    private const string NumberPattern = @"(?:-?\d{1,4}(?:\.(?:\d{1,3}|[A-Za-z]{1,3}))?[A-Za-z]{0,2}½?|½)";

    private static readonly FrozenSet<string> FileExtensions =
        new[] { ".cbz", ".cbr", ".cb7", ".cbt", ".pdf", ".zip", ".rar", ".7z", ".tar", ".epub" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, decimal> Fractions =
        new Dictionary<string, decimal> { ["½"] = 0.5m }.ToFrozenDictionary();

    public static ComicFileName? Read(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Length > LongestPath) return null;
        var parts = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return null;

        var folder = FolderName.Read(parts[..^1]);
        var extension = Path.GetExtension(parts[^1]);
        var name = WithSpaces(FileExtensions.Contains(extension) ? parts[^1][..^extension.Length] : parts[^1]);
        name = CopySuffix().Replace(name, string.Empty).Trim();

        var draft = new Draft(name);
        var series = Tidy(draft.Series);
        if (folder.Series != null && (series == null || (draft.Issue != null && series.All(c => !char.IsLetterOrDigit(c))))) series = folder.Series;
        if (folder.Series != null && draft.Issue != null && SameText(name, folder.Series))
        {
            return new ComicFileName { Series = folder.Series, VolumeYear = folder.Year, Year = draft.Year };
        }
        if (series == null)
        {
            if ((Tidy(Brackets().Replace(name, " ")) ?? Tidy(name)) is not { } whole) return null;
            return new ComicFileName { Series = whole, Kind = draft.Kind ?? ComicFileKind.Standalone, Year = draft.Year ?? draft.VolumeYear, ScanGroup = draft.ScanGroup };
        }

        var volume = draft.Volume ?? folder.Volume;
        return new ComicFileName
        {
            Series = series,
            Kind = draft.Kind ?? (draft.Issue != null ? ComicFileKind.Issue : draft.Volume != null ? ComicFileKind.CollectedVolume : ComicFileKind.Standalone),
            Volume = volume,
            VolumeEnd = draft.VolumeEnd,
            VolumeYear = draft.VolumeYear ?? folder.Year,
            Year = draft.Year,
            Issue = draft.Issue,
            IssueEnd = draft.IssueEnd,
            IssueCount = draft.IssueCount,
            IssueTitle = Tidy(draft.IssueTitle),
            ScanGroup = draft.ScanGroup
        };
    }

    public static int CopyNumberOf(string path) =>
        CopySuffix().Match(Path.GetFileNameWithoutExtension(path)) is { Success: true } match ? int.Parse(match.Value.Trim(' ', '(', ')'), CultureInfo.InvariantCulture) : 0;

    public static decimal? OrderOf(string? issue)
    {
        if (string.IsNullOrWhiteSpace(issue)) return null;
        if (Fractions.TryGetValue(issue, out var fraction)) return fraction;
        var match = LeadingNumber().Match(issue);
        if (!match.Success || !decimal.TryParse(match.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) return null;
        return issue.EndsWith('½') ? number + 0.5m : number;
    }

    internal static string? CleanIssue(string? number)
    {
        if (string.IsNullOrWhiteSpace(number)) return null;
        var negative = number.StartsWith('-');
        var digits = number.TrimStart('-');
        var start = 0;
        while (start < digits.Length - 1 && digits[start] == '0' && char.IsAsciiDigit(digits[start + 1])) start++;
        return (negative ? "-" : string.Empty) + digits[start..].ToUpperInvariant();
    }

    private static string WithSpaces(string name)
    {
        if (name.Contains(' ')) return name;
        if (name.Contains('_')) return name.Replace("__", " () ").Replace('_', ' ');
        return DottedName().IsMatch(name) ? name.Replace('.', ' ') : name;
    }

    private static string? Tidy(string? text)
    {
        if (text == null) return null;
        var tidy = Spaces().Replace(text, " ").Trim(' ', '-', '–', '—', '_', ',', ':', '#');
        return tidy.Length == 0 ? null : tidy;
    }

    private static bool SameText(string one, string other) => string.Equals(Tidy(one), Tidy(other), StringComparison.OrdinalIgnoreCase);

    private static int? YearIn(string text) =>
        BracketYear().Match(text) is { Success: true } match ? int.Parse(match.Groups["Year"].Value, CultureInfo.InvariantCulture) : null;

    private readonly record struct FolderName(string? Series, int? Volume, int? Year)
    {
        public static FolderName Read(string[] folders)
        {
            int? volume = null;
            int? year = null;
            for (var i = folders.Length - 1; i >= 0; i--)
            {
                var name = WithSpaces(folders[i]);
                var folderYear = Brackets().Matches(name).Select(bracket => YearIn(bracket.Groups["Text"].Value)).FirstOrDefault(found => found != null);
                var plain = Tidy(Brackets().Replace(name, " "));
                if (plain == null) continue;

                var volumeOnly = VolumeFolder().Match(plain);
                if (volumeOnly.Success)
                {
                    volume ??= int.Parse(volumeOnly.Groups["Volume"].Value, CultureInfo.InvariantCulture);
                    year ??= folderYear;
                    if (volume >= 1900)
                    {
                        year ??= volume;
                        volume = null;
                    }
                    continue;
                }
                if (GroupingFolder().IsMatch(plain)) continue;
                return new FolderName(plain, volume, year ?? folderYear);
            }
            return new FolderName(null, volume, year);
        }
    }

    private sealed class Draft
    {
        private const char Mark = '\u0001';

        public Draft(string name)
        {
            var brackets = Brackets().Matches(name).ToList();
            var main = Brackets().Replace(name, " " + Mark + " ");
            ReadKind(ref main);
            ReadVolume(ref main);
            ReadNumbers(main);
            ReadBrackets(name, brackets, main);
        }

        public string? Series { get; private set; }
        public ComicFileKind? Kind { get; private set; }
        public int? Volume { get; private set; }
        public int? VolumeEnd { get; private set; }
        public int? VolumeYear { get; private set; }
        public int? Year { get; private set; }
        public string? Issue { get; private set; }
        public string? IssueEnd { get; private set; }
        public int? IssueCount { get; private set; }
        public string? IssueTitle { get; private set; }
        public string? ScanGroup { get; private set; }

        private int BracketsBeforeNumber { get; set; }

        private void ReadKind(ref string main)
        {
            var match = KindWord().Match(main);
            if (!match.Success) return;
            Kind = KindOf(match.Value);
            main = main.Remove(match.Index, match.Length).Insert(match.Index, $" {KindMark} ");
        }

        private static ComicFileKind KindOf(string word) => word.Trim().ToLowerInvariant().Replace('-', ' ') switch
        {
            "annual" => ComicFileKind.Annual,
            "special" or "fcbd" => ComicFileKind.Special,
            "one shot" or "oneshot" or "os" => ComicFileKind.OneShot,
            "tpb" or "trade paperback" => ComicFileKind.TradePaperback,
            "hc" or "hard cover" or "hardcover" => ComicFileKind.Hardcover,
            "omnibus" => ComicFileKind.Omnibus,
            _ => ComicFileKind.GraphicNovel
        };

        private void ReadVolume(ref string main)
        {
            var match = VolumeWord().Match(main);
            if (!match.Success) return;
            var number = int.Parse(match.Groups["Volume"].Value, CultureInfo.InvariantCulture);
            if (number >= 1900) VolumeYear = number;
            else Volume = number;
            if (match.Groups["End"].Success) VolumeEnd = int.Parse(match.Groups["End"].Value, CultureInfo.InvariantCulture);
            main = main.Remove(match.Index, match.Length).Insert(match.Index, $" {VolumeMark} ");
        }

        private void ReadNumbers(string main)
        {
            var match = MarkedNumber().Match(main);
            if (!match.Success) match = ReadBareNumber(main);

            var end = match.Success ? match.Index : main.Length;
            if (match.Success)
            {
                Issue = CleanIssue(match.Groups["Issue"].Value);
                IssueEnd = match.Groups["End"].Success ? CleanIssue(match.Groups["End"].Value) : null;
                if (match.Groups["Count"].Success) IssueCount = int.Parse(match.Groups["Count"].Value, CultureInfo.InvariantCulture);
                var after = main[(match.Index + match.Length)..];
                IssueTitle = after.Split(Mark, KindMark, VolumeMark).Select(Tidy).FirstOrDefault(text => text != null);
            }
            BracketsBeforeNumber = main[..end].Count(c => c == Mark);

            var seriesEnd = main.IndexOfAny([Mark, KindMark, VolumeMark]);
            Series = main[..(seriesEnd >= 0 && seriesEnd < end ? seriesEnd : end)];
            if (!match.Success && Year is { } year && Tidy(Series) is { } named && named.EndsWith($" {year}", StringComparison.Ordinal)) Series = named[..^5];
            if (Tidy(Series) == null && seriesEnd >= 0 && seriesEnd < end)
            {
                Series = main[..end].Split(Mark, KindMark, VolumeMark).FirstOrDefault(text => Tidy(text) != null);
            }
            if (!match.Success && main.IndexOfAny([KindMark, VolumeMark]) is var at and >= 0)
            {
                IssueTitle = main[(at + 1)..].Split(Mark, KindMark, VolumeMark).Select(Tidy).FirstOrDefault(text => text != null);
            }
        }

        private Match ReadBareNumber(string main)
        {
            foreach (var match in BareNumber().Matches(main).Reverse())
            {
                var number = match.Groups["Issue"].Value;
                var hasWordsBefore = main[..match.Index].Any(char.IsLetterOrDigit) || main[..match.Index].Contains(VolumeMark) || main[..match.Index].Contains(KindMark);
                var wordsAfter = main[(match.Index + match.Length)..];
                if (!hasWordsBefore && wordsAfter.Any(char.IsLetterOrDigit) && !TitleAfterNumber().IsMatch(wordsAfter)) continue;
                if (hasWordsBefore && PlainYear().IsMatch(number))
                {
                    Year ??= int.Parse(number, CultureInfo.InvariantCulture);
                    continue;
                }
                return match;
            }
            return Match.Empty;
        }

        private void ReadBrackets(string name, List<Match> brackets, string main)
        {
            var unknown = new List<(string Text, int At)>();
            for (var i = 0; i < brackets.Count; i++)
            {
                var text = brackets[i].Groups["Text"].Value.Trim();
                if (YearIn(text) is { } year)
                {
                    if (i < BracketsBeforeNumber && Issue != null) VolumeYear ??= year;
                    else if (Year == null || i < BracketsBeforeNumber) Year = year;
                }
                else if (CountOf().Match(text) is { Success: true } count) IssueCount = int.Parse(count.Groups["Count"].Value, CultureInfo.InvariantCulture);
                else if (KindTag().IsMatch(text)) Kind ??= KindOf(text);
                else if (!KnownTag().IsMatch(text) && text.Length > 1) unknown.Add((text, i));
            }
            if (Issue == null && VolumeYear == null && brackets.Count > 0 && Volume != null && YearBeforeVolume(main, brackets) is { } started)
            {
                VolumeYear = started;
                if (Year == started) Year = null;
            }

            var afterNumber = unknown.Where(item => item.At >= BracketsBeforeNumber || Issue == null).Select(item => item.Text).ToList();
            if (afterNumber.Count > 0) ScanGroup = afterNumber[^1];
            else if (TrailingGroup().Match(name) is { Success: true } trailing) ScanGroup = trailing.Groups["Group"].Value;
        }

        private static int? YearBeforeVolume(string main, List<Match> brackets)
        {
            var before = main[..Math.Max(0, main.IndexOf(VolumeMark))].Count(c => c == Mark);
            return brackets.Take(before).Select(bracket => YearIn(bracket.Groups["Text"].Value)).FirstOrDefault(year => year != null);
        }
    }

    private const char KindMark = '\u0002';
    private const char VolumeMark = '\u0003';

    [GeneratedRegex(@"\s*[\(\[\{](?<Text>[^\(\)\[\]\{\}]*)[\)\]\}]")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"(?<![\d])(?<Year>(?:19|20)\d{2})(?!\d)")]
    private static partial Regex BracketYear();

    [GeneratedRegex(@"^(?:19[3-9]|20[0-3])\d$")]
    private static partial Regex PlainYear();

    [GeneratedRegex(@"\s\(\d\)$")]
    private static partial Regex CopySuffix();

    [GeneratedRegex(@"^(?:[^.]+\.){2,}[^.]+$")]
    private static partial Regex DottedName();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^-?\d+(?:\.\d+)?")]
    private static partial Regex LeadingNumber();

    [GeneratedRegex(@"^(?:v|vol\.?|volume)\s*(?<Volume>\d{1,4})$", RegexOptions.IgnoreCase)]
    private static partial Regex VolumeFolder();

    [GeneratedRegex(@"^(?:issues|annuals?|specials?|tpbs?|trades|one[- ]?shots|collected editions|extras)$", RegexOptions.IgnoreCase)]
    private static partial Regex GroupingFolder();

    [GeneratedRegex(@"(?<=\S\s+)(?:annual|special(?=\s*(?:#|\d|\u0001|$))|FCBD|one[- ]?shot|OS(?=\s*(?:\u0001|$))|TPB|trade paperback|HC|hard[- ]?cover|omnibus|GN|graphic novel)(?![\w'’])", RegexOptions.IgnoreCase)]
    private static partial Regex KindWord();

    [GeneratedRegex(@"(?<![\w.])(?:v|vol\.?|volumes?)\s*(?<Volume>\d{1,4})(?:\s*-\s*(?:v|vol\.?)?\s*(?<End>\d{1,3})(?=\s*(?:\u0001|$)))?(?![\w.]*\d)", RegexOptions.IgnoreCase)]
    private static partial Regex VolumeWord();

    [GeneratedRegex(@"(?:#\s*|(?<!\w)(?:issue|no\.|chapter|ch\.?|c(?=\d)|prog)\s*#?\s*)(?<Issue>\d{5,7}|" + NumberPattern + @")(?![\w])(?:\s*-\s*#?(?<End>\d{1,4}(?:\.\d+)?[A-Za-z]?)(?![\w]))?(?:\s+of\s+(?<Count>\d{1,4})(?!\w))?", RegexOptions.IgnoreCase)]
    private static partial Regex MarkedNumber();

    [GeneratedRegex(@"(?<![\w.'’-])(?<Issue>" + NumberPattern + @")(?![\w.'’%])(?:\s*-\s*(?<End>\d{1,4}(?:\.\d+)?)(?![\w.]))?(?:\s+of\s+(?<Count>\d{1,4})(?!\w))?")]
    private static partial Regex BareNumber();

    [GeneratedRegex(@"^\s*[-–—]\s")]
    private static partial Regex TitleAfterNumber();

    [GeneratedRegex(@"^(?:annual|special|FCBD|one[- ]?shot|OS|TPB|trade paperback|HC|hard[- ]?cover|omnibus|GN|graphic novel)$", RegexOptions.IgnoreCase)]
    private static partial Regex KindTag();

    [GeneratedRegex(@"^of\s+(?<Count>\d{1,4})$", RegexOptions.IgnoreCase)]
    private static partial Regex CountOf();

    [GeneratedRegex(@"^(?:digital(?:[- ](?:hd|sd|rip|first|exclusive))?|web(?:[- ]?rip)?|c2c|scan|hybrid|fixed|f\d?|repack|no ?ads|covers?|\d+ covers|variant.*|complete|retail|mature|english|en|color|colou?red|b&w|hd|sd|r\d|\d+p(?:x)?|\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex KnownTag();

    [GeneratedRegex(@"[\)\]]\s*-\s*(?<Group>[A-Za-z][\w.]{1,30})$")]
    private static partial Regex TrailingGroup();
}
