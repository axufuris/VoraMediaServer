using Vora.Application.Books;
using Vora.Application.Books.Reading;
using Vora.Application.Books.ReadAlong;

namespace Vora.Application.Tests.Books.ReadAlong;

public sealed class ReadAlongStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-read-along-").FullName;
    private readonly ReadAlongStore _store = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string BookPath => Path.Combine(_folder, "media", "Mr. Fog.epub");
    private string Kept => Path.Combine(_folder, "kept");

    private static ReadAlongMap Map(string audio = "a1", string href = "content/one.xhtml", params EbookNarrationItem[] items) =>
        new(ReadAlongMap.CurrentVersion, "b1", audio, "base", 0.95, 0.9,
        [
            new EbookNarrationPart(href, "audiobook", items.Length > 0 ? items : [new("vora-s0", 1, 2), new("vora-s1", 2.5, 4)]),
            new EbookNarrationPart("content/two.xhtml", "audiobook", [new("vora-s0", 10, 12)])
        ]);

    [Fact]
    public void Finds_what_it_kept_for_the_same_book_and_audio_only()
    {
        _store.Save(Map(), Kept);

        _store.Find(BookPath, "b1", "a1", Kept).Should().BeEquivalentTo(Map());
        _store.Find(BookPath, "b2", "a1", Kept).Should().BeNull();
        _store.Find(BookPath, "b1", "a2", Kept).Should().BeNull();
        Directory.GetFiles(Kept).Should().ContainSingle();
    }

    [Fact]
    public void Keeps_one_file_beside_the_book_for_every_narration()
    {
        _store.SaveBeside(BookPath, Map("a1"));
        _store.SaveBeside(BookPath, Map("a2"));
        _store.SaveBeside(BookPath, Map("a1"));

        Directory.GetFiles(Path.Combine(_folder, "media")).Select(Path.GetFileName).Should().Equal("Mr. Fog.vora-readalong.json.gz");
        _store.Find(BookPath, "b1", "a1", Kept).Should().NotBeNull();
        _store.Find(BookPath, "b1", "a2", Kept).Should().NotBeNull();
        _store.RemoveBeside(BookPath).Should().BeTrue();
        _store.RemoveBeside(BookPath).Should().BeFalse();
        _store.Find(BookPath, "b1", "a1", Kept).Should().BeNull();
    }

    public static TheoryData<string, string, double, double> Unsound => new()
    {
        { "https://evil.example/x", "vora-s0", 1, 2 },
        { "content/one.xhtml", "x\" onload=\"", 1, 2 },
        { "content/one.xhtml", "vora-s", 1, 2 },
        { "content/one.xhtml", "vora-s0", 5, 2 },
        { "content/one.xhtml", "vora-s0", 50, 60 }
    };

    [Theory]
    [MemberData(nameof(Unsound))]
    public void Ignores_a_file_beside_the_book_that_makes_no_sense(string href, string fragment, double begin, double end)
    {
        _store.SaveBeside(BookPath, Map("a1", href, new EbookNarrationItem(fragment, begin, end)));

        _store.Find(BookPath, "b1", "a1", Kept).Should().BeNull();
    }

    [Fact]
    public void Ignores_a_file_that_is_damaged_or_from_another_version()
    {
        _store.SaveBeside(BookPath, Map() with { Version = ReadAlongMap.CurrentVersion + 1 });
        _store.Find(BookPath, "b1", "a1", Kept).Should().BeNull();

        File.WriteAllText(ReadAlongStore.BesidePath(BookPath), "not a zip");
        _store.Find(BookPath, "b1", "a1", Kept).Should().BeNull();
    }

    [Fact]
    public void Goes_from_a_sentence_to_its_time_and_back()
    {
        var map = Map();

        map.TimeOf("content/two.xhtml", "vora-s0").Should().Be(10);
        map.TimeOf("content/two.xhtml", "vora-s9").Should().BeNull();
        map.SentenceAt(0.5).Should().BeNull();
        map.SentenceAt(9).Should().Be(("content/one.xhtml", "vora-s1"));
        map.SentenceAt(500).Should().Be(("content/two.xhtml", "vora-s0"));
    }

    [Fact]
    public void Knows_a_file_by_its_content_not_its_name()
    {
        var one = Path.Combine(_folder, "one.mp3");
        var two = Path.Combine(_folder, "two.mp3");
        var content = new byte[5_000_000];
        new Random(3).NextBytes(content);
        File.WriteAllBytes(one, content);
        File.WriteAllBytes(two, content);
        var before = BookFingerprint.Of(one);

        BookFingerprint.Of(two).Should().Be(before);
        BookFingerprint.Of([new BookFile(one, 1, "mp3"), new BookFile(two, 1, "mp3")]).Should().NotBe(before);

        content[^1]++;
        File.WriteAllBytes(two, content);
        BookFingerprint.Of(two).Should().NotBe(before);
        BookFingerprint.Of([new BookFile(one, 1, "mp3"), new BookFile(two, 1, "mp3")])
            .Should().NotBe(BookFingerprint.Of([new BookFile(two, 1, "mp3"), new BookFile(one, 1, "mp3")]));
    }
}
