using System.Globalization;
using System.Text.RegularExpressions;

namespace Vora.Application.Books.Scanning;

public static partial class CueSheet
{
    private const double FramesPerSecond = 75;

    public static IReadOnlyList<AudioChapter> Parse(string text, double durationSeconds)
    {
        var starts = new List<(double Start, string? Title)>();
        string? title = null;
        var insideTrack = false;

        foreach (var line in text.Split('\n'))
        {
            if (TrackLine().IsMatch(line))
            {
                insideTrack = true;
                title = null;
            }
            else if (insideTrack && TitleLine().Match(line) is { Success: true } named)
            {
                title = named.Groups["Title"].Value.Trim();
            }
            else if (insideTrack && IndexLine().Match(line) is { Success: true } index)
            {
                starts.Add((Seconds(index), title));
                insideTrack = false;
            }
        }

        var ordered = starts.Where(s => s.Start < durationSeconds).OrderBy(s => s.Start).ToList();
        return ordered
            .Select((chapter, i) => new AudioChapter(chapter.Start, i + 1 < ordered.Count ? ordered[i + 1].Start : durationSeconds, chapter.Title))
            .ToList();
    }

    private static double Seconds(Match index) =>
        int.Parse(index.Groups["Minutes"].Value, CultureInfo.InvariantCulture) * 60d
        + int.Parse(index.Groups["Seconds"].Value, CultureInfo.InvariantCulture)
        + int.Parse(index.Groups["Frames"].Value, CultureInfo.InvariantCulture) / FramesPerSecond;

    [GeneratedRegex(@"^\s*TRACK\s+\d+\s+AUDIO", RegexOptions.IgnoreCase)]
    private static partial Regex TrackLine();

    [GeneratedRegex(@"^\s*TITLE\s+""?(?<Title>[^""\r]*)""?", RegexOptions.IgnoreCase)]
    private static partial Regex TitleLine();

    [GeneratedRegex(@"^\s*INDEX\s+01\s+(?<Minutes>\d{1,5}):(?<Seconds>\d{2}):(?<Frames>\d{2})", RegexOptions.IgnoreCase)]
    private static partial Regex IndexLine();
}
