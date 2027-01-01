using System.Text;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;
using Vora.Application.Books.Files.Kindle;

namespace Vora.Application.Tests.Books.Files.Kindle;

public class Kf8BookTests
{
    private static readonly byte[] Font = [0, 1, 0, 0, .. Enumerable.Range(0, 2500).Select(number => (byte)(number * 7))];

    private static KindleBuilder Book(string[] styles, params string[] chapters)
    {
        var text = new StringBuilder();
        var skeletons = new List<(string, Dictionary<int, int[]>)>();
        var fragments = new List<(string, Dictionary<int, int[]>)>();
        for (var number = 0; number < chapters.Length; number++)
        {
            var skeleton = """<html xmlns="http://www.w3.org/1999/xhtml"><head><title>t</title><link href="kindle:flow:0001?mime=text/css" rel="stylesheet" type="text/css"/><link href="page-template.xpgt" rel="stylesheet"/></head><body aid="B"></body></html>""";
            var start = Encoding.UTF8.GetByteCount(text.ToString());
            skeletons.Add(($"SKEL{number:0000000000}", new() { [1] = [1], [6] = [start, skeleton.Length] }));
            fragments.Add(((start + skeleton.IndexOf("</body>", StringComparison.Ordinal)).ToString("0000000000"), new() { [3] = [number], [6] = [0, Encoding.UTF8.GetByteCount(chapters[number])] }));
            text.Append(skeleton).Append(chapters[number]);
        }

        var starts = new List<int> { 0 };
        foreach (var style in styles)
        {
            starts.Add(Encoding.UTF8.GetByteCount(text.ToString()));
            text.Append(style);
        }
        var end = Encoding.UTF8.GetByteCount(text.ToString());
        string[] labels = ["Chapter One", "Chapter Two"];
        return new KindleBuilder
        {
            Version = 8,
            Text = text.ToString(),
            SkeletonIndex = KindleBuilder.Index([(1, 1), (6, 2)], skeletons),
            FragmentIndex = KindleBuilder.Index([(3, 1), (6, 2)], fragments),
            ContentsIndex = KindleBuilder.Index([(3, 1), (4, 1), (6, 2)],
                chapters.Take(2).Select((_, number) => (number.ToString(), new Dictionary<int, int[]> { [3] = [KindleBuilder.LabelOffset(labels, number)], [4] = [0], [6] = [number, 0] })), labels),
            GuideIndex = KindleBuilder.Index([(1, 1), (6, 2)], [("text", new() { [1] = [0], [6] = [1, 0] })], "Start"),
            FlowTable = [.. "FDST"u8, .. KindleBuilder.Number(12), .. KindleBuilder.Number((uint)starts.Count),
                .. starts.SelectMany((start, index) => KindleBuilder.Number((uint)start).Concat(KindleBuilder.Number((uint)(index + 1 < starts.Count ? starts[index + 1] : end))))],
            FlowCount = starts.Count,
            Resources = { TestPictures.Jpeg(40, 50), KindleBuilder.Font(Font, [1, 2, 3, 4, 5]) }
        };
    }

    internal static KindleBuilder Novel() => Book(
        ["""@font-face { src: url(kindle:embed:0002?mime=application/x-font) } @import url(kindle:flow:0002?mime=text/css);""", "p { color: red }",
            """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1 1"><image href="kindle:embed:0001?mime=image/jpeg"/></svg>"""],
        """<h1 id="c1" aid="1">Öne</h1><p aid="2">Dark.</p><p aid="3"><a href="kindle:pos:fid:0001:off:0000000000">next</a> <img src="kindle:embed:0001?mime=image/jpeg"/><img src="kindle:flow:0003?mime=image/svg+xml"/></p>""",
        """<h1 aid="4">Two</h1><p aid="5" onclick="x()" data-AmznRemoved="1">Light. <a href="kindle:pos:fid:0000:off:0000000000">back</a></p><script>x()</script>""");

    [Fact]
    public void Converts_chapters_styles_fonts_drawings_and_links()
    {
        using var epub = ConvertedBook.Of(Novel().With(129, "kindle:embed:0001"));

        epub.Book.Spine.Should().HaveCount(2, "the first page already shows the cover picture");
        epub.Book.Contents.Select(entry => (entry.Title, entry.Path, entry.Fragment)).Should().Equal(
            ("Chapter One", "EPUB/text/part0001.xhtml", "c1"), ("Chapter Two", "EPUB/text/part0002.xhtml", "aid-4"));
        epub.Book.Landmarks.Should().ContainSingle(landmark => landmark.Type == "bodymatter").Which.Path.Should().Be("EPUB/text/part0002.xhtml");
        epub.DeadLinks().Should().BeEmpty();
        epub.ReadCover()?.Width.Should().Be(40);

        var first = epub.Page("text/part0001.xhtml");
        first.Should().Contain("Öne").And.Contain("part0002.xhtml#aid-4").And.Contain("<image href=\"../images/image0001.jpg\"");
        first.Should().NotContain("kindle:").And.NotContain("xpgt").And.NotContain(" aid=");
        epub.Page("text/part0002.xhtml").Should().Contain("part0001.xhtml#c1").And.NotContain("onclick").And.NotContain("script").And.NotContain("Amzn");
        epub.Page("styles/style0001.css").Should().Contain("url(../fonts/font0002.ttf)").And.Contain("url(../styles/style0002.css)");
        epub.Page("styles/style0002.css").Should().Be("p { color: red }");
        epub.ReadResource("EPUB/fonts/font0002.ttf").Should().Equal(Font);
    }

    [Fact]
    public void Reads_a_long_chain_of_styles_that_ends_in_a_circle()
    {
        const int count = 5_000;
        var styles = Enumerable.Range(2, count).Select(next => $"@import url(kindle:flow:{Base32(next > count ? 1 : next)}?mime=text/css);").ToArray();

        using var epub = ConvertedBook.Of(Book(styles, "<p>x</p>"));

        epub.Book.Resources.Count(resource => resource.MediaType == "text/css").Should().Be(count);

        static string Base32(int value) => value == 0 ? "" : Base32(value / 32) + "0123456789ABCDEFGHIJKLMNOPQRSTUV"[value % 32];
    }

    [Fact]
    public void Prefers_the_newer_book_in_a_file_that_holds_both()
    {
        var old = new KindleBuilder { Text = "<p>Old words</p>", Resources = { TestPictures.Jpeg(70, 80) } }.With(121, 0xFFFFFFFE);
        var file = KindleBuilder.Database([.. old.Records(), "BOUNDARY"u8.ToArray(), .. Book(["p {}"], "<p>New words</p>").Records()]);

        using var kindle = KindleFile.Open(new MemoryStream(file));
        using var epub = ConvertedBook.Of(file);

        kindle.Format.Should().Be(BookFileFormat.Azw3);
        epub.Page("text/part0001.xhtml").Should().Contain("New words");
    }

    [Fact]
    public void Keeps_a_fixed_layout_and_its_reading_direction()
    {
        using var epub = ConvertedBook.Of(Novel().With(122, "true").With(126, "800x1200").With(527, "rtl"));

        epub.Book.IsFixedLayout.Should().BeTrue();
        epub.Book.PageProgression.Should().Be(EpubPageProgression.RightToLeft);
        epub.Page("text/part0001.xhtml").Should().Contain("width=800, height=1200");
    }

    [Fact]
    public void Refuses_chapters_that_repeat_the_text_without_end()
    {
        var builder = Book([], "<p>x</p>");
        builder.SkeletonIndex = KindleBuilder.Index([(1, 1), (6, 2)], Enumerable.Range(0, 50).Select(number => ($"SKEL{number:0000000000}", new Dictionary<int, int[]> { [1] = [1], [6] = [0, 50] })));
        builder.FragmentIndex = KindleBuilder.Index([(3, 1), (6, 2)], Enumerable.Range(0, 50).Select(number => ("0000000010", new Dictionary<int, int[]> { [3] = [0], [6] = [0, 100] })));

        ConvertedBook.ProblemOf(() => ConvertedBook.Bytes(builder.Build())).Should().Be(BookFileProblem.Damaged);
    }
}
