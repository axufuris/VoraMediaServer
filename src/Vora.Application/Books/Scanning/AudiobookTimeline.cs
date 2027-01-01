using System.Text.RegularExpressions;
using Vora.Domain.Enums;

namespace Vora.Application.Books.Scanning;

public sealed record AudiobookFile(string Path, long SizeBytes, AudiobookFileFacts Facts, AudiobookTags Tags);

public sealed record TimelineChapter(string Title, double StartSeconds, double EndSeconds, ChapterSource Source);

public static partial class AudiobookTimeline
{
    private const double ShortestChapterSeconds = 0.5;
    private const int LongestTitle = 500;

    public static IReadOnlyList<TimelineChapter> Chapters(IReadOnlyList<AudiobookFile> files, string bookTitle, IReadOnlyList<AudioChapter>? cueChapters = null)
    {
        if (files.Count == 1)
        {
            var own = Tidy(files[0].Facts.Chapters, files[0].Facts.DurationSeconds);
            if (own.Count > 1) return Named(own, 0, ChapterSource.File, 0);
            return cueChapters is { Count: > 1 } ? Named(cueChapters, 0, ChapterSource.CueSheet, 0) : [];
        }

        var chapters = new List<TimelineChapter>();
        var offset = 0d;
        foreach (var file in files)
        {
            var inside = Tidy(file.Facts.Chapters, file.Facts.DurationSeconds);
            if (inside.Count > 1)
            {
                chapters.AddRange(Named(inside, offset, ChapterSource.File, chapters.Count));
            }
            else
            {
                chapters.Add(new TimelineChapter(
                    FileTitle(file, bookTitle) ?? NumberedTitle(chapters.Count),
                    offset,
                    offset + file.Facts.DurationSeconds,
                    ChapterSource.FilePerChapter));
            }
            offset += file.Facts.DurationSeconds;
        }
        return chapters;
    }

    public static IReadOnlyList<AudiobookFile> InOrder(string root, IReadOnlyList<AudiobookFile> files)
    {
        int Disc(AudiobookFile file) => AudiobookFolders.DiscOf(root, file.Path) is > 0 and var folder ? folder : file.Tags.Disc ?? 0;

        var tracksTellThemApart = files.All(f => f.Tags.Track > 0)
            && files.Select(f => (Disc(f), f.Tags.Track)).Distinct().Count() == files.Count;

        return files
            .OrderBy(Disc)
            .ThenBy(f => tracksTellThemApart ? f.Tags.Track : 0)
            .ThenBy(f => Path.GetFileName(f.Path), NaturalNameComparer.Instance)
            .ToList();
    }

    private static List<AudioChapter> Tidy(IReadOnlyList<AudioChapter> chapters, double duration)
    {
        var ordered = chapters.Where(c => c.StartSeconds < duration).OrderBy(c => c.StartSeconds).ToList();
        var tidy = new List<AudioChapter>();
        foreach (var chapter in ordered)
        {
            if (tidy.Count > 0 && chapter.StartSeconds - tidy[^1].StartSeconds < ShortestChapterSeconds) continue;
            tidy.Add(chapter);
        }
        return tidy
            .Select((c, i) => c with { EndSeconds = i + 1 < tidy.Count ? tidy[i + 1].StartSeconds : duration })
            .ToList();
    }

    private static List<TimelineChapter> Named(IReadOnlyList<AudioChapter> chapters, double offset, ChapterSource source, int before) =>
        chapters
            .Select((c, i) => new TimelineChapter(
                string.IsNullOrWhiteSpace(c.Title) ? NumberedTitle(before + i) : Limit(c.Title.Trim()),
                offset + c.StartSeconds,
                offset + c.EndSeconds,
                source))
            .ToList();

    private static string? FileTitle(AudiobookFile file, string bookTitle)
    {
        var book = BookNames.TitleKey(bookTitle);
        return ChapterName(file.Tags.Title, book) ?? ChapterName(Path.GetFileNameWithoutExtension(file.Path), book);
    }

    private static string? ChapterName(string? name, string bookKey)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var cleaned = LeadingNumber().Replace(name, string.Empty).Trim();
        var key = BookNames.TitleKey(cleaned);
        if (key.Length == 0 || key.All(char.IsDigit) || (bookKey.Length > 0 && key.Contains(bookKey, StringComparison.Ordinal))) return null;
        return Limit(cleaned);
    }

    private static string NumberedTitle(int index) => $"Chapter {index + 1}";

    private static string Limit(string title) => title.Length > LongestTitle ? title[..LongestTitle] : title;

    [GeneratedRegex(@"^\s*\d{1,4}\s*[-._)]\s*|^\s*\d{1,4}\s+(?=\p{L})")]
    private static partial Regex LeadingNumber();
}
