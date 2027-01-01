using System.Text;
using Vora.Application.Books.Files;
using Vora.Application.Books.Reading;
using Vora.Application.Tests.Books.Files.Epub;
using Vora.Application.Tests.Books.Files.Kindle;

namespace Vora.Application.Tests.Books.Reading;

public sealed class EbookShelfTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-shelf-").FullName;
    private readonly EbookShelf _shelf = new();

    private string Converted => Path.Combine(_folder, "converted");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Save(string name, byte[] content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private Ebook Open(string path) => _shelf.Open(path, Converted, TestContext.Current.CancellationToken);

    [Fact]
    public void Keeps_a_parsed_book_until_its_file_changes()
    {
        var path = Save("a.epub", new EpubBuilder().Build());
        var first = Open(path);

        Open(path).Should().BeSameAs(first);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
        Open(path).Should().NotBeSameAs(first);
        Directory.Exists(Converted).Should().BeFalse();
    }

    [Fact]
    public void Forgets_the_book_read_longest_ago()
    {
        var path = Save("a.epub", new EpubBuilder().Build());
        var first = Open(path);
        for (var number = 0; number < 16; number++) Open(Save($"{number}.epub", new EpubBuilder().Build()));

        Open(path).Should().NotBeSameAs(first);
    }

    [Fact]
    public void Converts_a_kindle_book_once_and_replaces_it_when_the_file_changes()
    {
        var path = Save("a.mobi", new KindleBuilder { Text = "<p>Old words</p>" }.Build());
        var books = new Ebook[8];
        Parallel.For(0, books.Length, number => books[number] = Open(path));

        var converted = Directory.GetFiles(Converted).Should().ContainSingle().Subject;
        var written = File.GetLastWriteTimeUtc(converted);
        Open(path);
        File.GetLastWriteTimeUtc(converted).Should().Be(written);

        File.WriteAllBytes(path, new KindleBuilder { Text = "<p>Brand new words</p>" }.Build());
        var page = Open(path).Read("EPUB/text/part0001.xhtml", TestContext.Current.CancellationToken);

        Encoding.UTF8.GetString(page?.Content ?? []).Should().Contain("Brand new words");
        Directory.GetFiles(Converted).Should().ContainSingle().Which.Should().NotBe(converted);
    }

    [Fact]
    public void Leaves_nothing_behind_when_a_book_cannot_be_opened()
    {
        var damaged = Save("a.mobi", new KindleBuilder { Text = "<html></html>" }.Build());
        var text = Save("b.epub", "hello"u8.ToArray());

        var openDamaged = () => Open(damaged);
        var openText = () => Open(text);

        openDamaged.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.Damaged);
        openText.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.NotABook);
        Directory.GetFiles(Converted).Should().BeEmpty();
    }
}
