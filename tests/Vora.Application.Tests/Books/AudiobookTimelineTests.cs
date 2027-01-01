using Vora.Application.Books;
using Vora.Application.Books.Scanning;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Books;

public class AudiobookTimelineTests
{
    private static AudiobookFile File(string name, double seconds, AudiobookTags? tags = null, params AudioChapter[] chapters) =>
        new(Path.Combine(Path.GetTempPath(), "book", name), 1, new AudiobookFileFacts(seconds, "mp3", 2, 64000, chapters), tags ?? AudiobookTags.None);

    [Fact]
    public void A_single_file_keeps_its_own_chapters()
    {
        var chapters = AudiobookTimeline.Chapters([File("b.m4b", 100, null, new AudioChapter(0, 40, "Arrival"), new AudioChapter(40, 99, null))], "The Harbour");

        Assert.Equal(["Arrival", "Chapter 2"], chapters.Select(c => c.Title));
        Assert.Equal((40d, 100d, ChapterSource.File), (chapters[1].StartSeconds, chapters[1].EndSeconds, chapters[1].Source));
    }

    [Fact]
    public void A_single_file_without_chapters_has_none()
    {
        Assert.Empty(AudiobookTimeline.Chapters([File("b.m4b", 100)], "The Harbour"));
    }

    [Fact]
    public void Each_file_is_a_chapter_on_one_timeline()
    {
        var chapters = AudiobookTimeline.Chapters([File("01 - Arrival.mp3", 60), File("02 - The Harbour.mp3", 30), File("03.mp3", 10)], "The Harbour");

        Assert.Equal(["Arrival", "Chapter 2", "Chapter 3"], chapters.Select(c => c.Title));
        Assert.Equal([0d, 60d, 90d], chapters.Select(c => c.StartSeconds));
        Assert.Equal(100d, chapters[^1].EndSeconds);
    }

    [Fact]
    public void Chapters_inside_later_files_are_moved_along()
    {
        var chapters = AudiobookTimeline.Chapters([File("1.m4b", 50), File("2.m4b", 50, null, new AudioChapter(0, 20, "Two"), new AudioChapter(20, 50, "Three"))], "X");

        Assert.Equal([0d, 50d, 70d], chapters.Select(c => c.StartSeconds));
    }

    [Fact]
    public void Tracks_order_the_files_only_when_they_tell_them_apart()
    {
        var root = Path.GetTempPath();
        var tagged = AudiobookTimeline.InOrder(root, [File("a.mp3", 1, new AudiobookTags { Track = 2 }), File("b.mp3", 1, new AudiobookTags { Track = 1 })]);
        var repeated = AudiobookTimeline.InOrder(root, [File("10.mp3", 1, new AudiobookTags { Track = 1 }), File("9.mp3", 1, new AudiobookTags { Track = 1 })]);

        Assert.Equal(["b.mp3", "a.mp3"], tagged.Select(f => Path.GetFileName(f.Path)));
        Assert.Equal(["9.mp3", "10.mp3"], repeated.Select(f => Path.GetFileName(f.Path)));
    }

    [Fact]
    public void Reads_a_cue_sheet()
    {
        const string cue = "TITLE \"The Harbour\"\r\nFILE \"b.mp3\" MP3\r\n  TRACK 01 AUDIO\r\n    TITLE \"Arrival\"\r\n    INDEX 01 00:00:00\r\n  TRACK 02 AUDIO\r\n    TITLE \"Storm\"\r\n    INDEX 01 75:30:00\r\n";

        var chapters = CueSheet.Parse(cue, 6000);

        Assert.Equal([new AudioChapter(0, 4530, "Arrival"), new AudioChapter(4530, 6000, "Storm")], chapters);
    }

    [Theory]
    [InlineData("0-306-40615-2", "9780306406157")]
    [InlineData("978-0-306-40615-7", "9780306406157")]
    [InlineData("978-0-306-40615-8", null)]
    [InlineData("12345", null)]
    public void Checks_an_isbn(string text, string? expected) => Assert.Equal(expected, BookIdentifiers.Isbn13(text));

    [Fact]
    public void Splits_the_people_in_one_field()
    {
        Assert.Equal(["Ada Lane", "Tom Reed, Jr.", "Kim West"], BookNames.SplitPeople("Ada Lane, Tom Reed, Jr. & Kim West"));
        Assert.Equal(["Tom Reed"], BookNames.SplitPeople("Narrated by Tom Reed"));
    }
}
