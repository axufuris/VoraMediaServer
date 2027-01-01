using System.Text;
using Vora.Application.Books.Files;

namespace Vora.Application.Tests.Books.Files;

public class BookXmlTests
{
    private static string? Read(string xml, BookArchiveLimits? limits = null) =>
        BookXml.Load(Encoding.UTF8.GetBytes(xml), limits ?? BookArchiveLimits.Default, "test").Root?.Value;

    private static BookFileProblem ProblemOf(Func<string?> read) => read.Should().Throw<BookFileException>().Which.Problem;

    [Fact]
    public void Never_resolves_an_external_entity()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "secret");
            var xml = $"""<!DOCTYPE a [<!ENTITY x SYSTEM "{new Uri(path)}">]><a>&x;</a>""";

            ProblemOf(() => Read(xml)).Should().Be(BookFileProblem.Damaged);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Never_expands_an_entity_bomb() =>
        ProblemOf(() => Read("""<!DOCTYPE a [<!ENTITY b "bb"><!ENTITY c "&b;&b;">]><a>&c;</a>""")).Should().Be(BookFileProblem.Damaged);

    [Fact]
    public void Reads_the_doctype_and_named_entities_old_books_use() =>
        Read("""
            <!DOCTYPE html PUBLIC "-//W3C//DTD XHTML 1.1//EN" "http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd"><a>caf&eacute;&nbsp;&amp;</a>
            """).Should().Be("café\u00A0&");

    [Fact]
    public void Refuses_deep_nesting()
    {
        var deep = string.Concat(Enumerable.Repeat("<a>", 100_000)) + string.Concat(Enumerable.Repeat("</a>", 100_000));

        ProblemOf(() => Read(deep)).Should().Be(BookFileProblem.UnsafeXml);
    }

    [Fact]
    public void Refuses_a_huge_document() =>
        ProblemOf(() => Read("<a>12345</a>", new BookArchiveLimits { MaxXmlBytes = 5 })).Should().Be(BookFileProblem.TooLarge);

    [Fact]
    public void Follows_the_declared_encoding()
    {
        var content = BookXml.Windows1252.GetBytes("""<?xml version="1.0" encoding="windows-1252"?><a>“é”</a>""");

        BookXml.Load(content, BookArchiveLimits.Default, "test").Root?.Value.Should().Be("“é”");
    }

    [Fact]
    public void Reads_utf16_with_a_byte_order_mark()
    {
        byte[] content = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("""<?xml version="1.0" encoding="utf-16"?><a>é</a>""")];

        BookXml.Load(content, BookArchiveLimits.Default, "test").Root?.Value.Should().Be("é");
    }
}
