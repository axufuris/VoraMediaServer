using FluentAssertions;
using Vora.Application.Books.Import;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Books.Import;

public class ReadingExportTests
{
    public const string GoodreadsHeader = "Book Id,Title,Author,Author l-f,Additional Authors,ISBN,ISBN13,My Rating,Average Rating,Publisher,Binding,Number of Pages,Year Published,Original Publication Year,Date Read,Date Added,Bookshelves,Bookshelves with positions,Exclusive Shelf,My Review,Spoiler,Private Notes,Read Count,Owned Copies";
    public const string StoryGraphHeader = "Title,Authors,Contributors,ISBN/UID,Format,Read Status,Date Added,Last Date Read,Dates Read,Read Count,Star Rating,Review";

    [Fact]
    public void A_Calibre_catalogue_gives_ratings_and_what_its_read_column_marks()
    {
        var export = ReadingExport.Read("\uFEFFauthor_sort,authors,isbn,rating,title,title_sort,uuid,#read\n\"Example, Ada\",\"Ada Example & Bo Sample\",\"9780306406157\",\"4.5\",\"Salt\",\"Salt\",\"made-up\",\"True\"\n\"\",\"Ada Example\",\"\",\"\",\"Stone\",\"Stone\",\"made-up-2\",\"\"\n")!;

        export.Source.Should().Be(ReadingExportSource.Calibre);
        export.Books[0].Should().BeEquivalentTo(new { Title = "Salt", Isbn = "9780306406157", Shelf = ExportedShelf.Read, Rating = 9m });
        export.Books[0].Authors.Should().Equal("Ada Example", "Bo Sample");
        export.Books[1].Should().BeEquivalentTo(new { Shelf = ExportedShelf.Other, Rating = (decimal?)null });
    }

    [Fact]
    public void A_goodreads_row_is_read()
    {
        var export = ReadingExport.Read(GoodreadsHeader + "\r\n"
            + "11,\"The Paper Lighthouse (Harbour Lights, #2)\",Ada Example,\"Example, Ada\",Bo Sample,\"=\"\"0306406152\"\"\",\"=\"\"9780306406157\"\"\",4,3.9,Made Up,Kindle Edition,300,2001,2000,2023/01/15,2022/12/01,,,read,\"Two lines,\nand a \"\"quote\"\"\",,,2,0\r\n");

        export!.Source.Should().Be(ReadingExportSource.Goodreads);
        var book = export.Books.Should().ContainSingle().Subject;
        book.Title.Should().Be("The Paper Lighthouse");
        book.Authors.Should().Equal("Ada Example", "Bo Sample");
        book.Isbn.Should().Be("9780306406157");
        book.Format.Should().Be(BookFormat.EBook);
        book.Shelf.Should().Be(ExportedShelf.Read);
        book.Rating.Should().Be(8);
        book.TimesRead.Should().Be(2);
        book.Reads.Should().Equal(new ExportedRead(null, new DateOnly(2023, 1, 15)));
        book.AddedOn.Should().Be(new DateOnly(2022, 12, 1));
    }

    [Fact]
    public void Empty_goodreads_values_are_left_out()
    {
        var book = ReadingExport.Read(GoodreadsHeader + "\n12,Salt,Ada Example,,,\"=\"\"\"\"\",\"=\"\"\"\"\",0,,,,,,,,2022/12/01,,,to-read,,,,0,0\n")!.Books.Single();

        book.Isbn.Should().BeNull();
        book.Rating.Should().BeNull();
        book.Reads.Should().BeEmpty();
        book.Shelf.Should().Be(ExportedShelf.ToRead);
    }

    [Theory]
    [InlineData("=\"9780306406157\"", "9780306406157")]
    [InlineData("=\"\"", null)]
    public void An_isbn_kept_as_text_for_a_spreadsheet_is_read(string field, string? isbn) =>
        ReadingExport.Read($"Title,Author,ISBN13,Exclusive Shelf\nSalt,Ada Example,{field},read\n")!.Books.Single().Should().BeEquivalentTo(new { Isbn = isbn, Shelf = ExportedShelf.Read });

    [Fact]
    public void A_storygraph_row_keeps_every_read_and_quarter_stars()
    {
        var export = ReadingExport.Read("\uFEFF" + StoryGraphHeader + "\nSalt,Ada Example,,9780306406157,audio,read,2020/01/01,2023/05/08,\"2022/01/01-2022/01/10, 2023/05/08\",2,4.25,\n");

        export!.Source.Should().Be(ReadingExportSource.StoryGraph);
        var book = export.Books.Single();
        book.Format.Should().Be(BookFormat.Audiobook);
        book.Rating.Should().Be(8.5m);
        book.Reads.Should().Equal(
            new ExportedRead(new DateOnly(2022, 1, 1), new DateOnly(2022, 1, 10)),
            new ExportedRead(null, new DateOnly(2023, 5, 8)));
    }

    [Theory]
    [InlineData("2022/01/01-", 0)]
    [InlineData("2022/13/45", 0)]
    [InlineData("0001/01/01", 0)]
    [InlineData("2022-01-05", 1)]
    public void Only_whole_dates_count_as_read(string dates, int reads) =>
        ReadingExport.Read($"{StoryGraphHeader}\nSalt,Ada Example,,,digital,read,,,{dates},1,,\n")!.Books.Single().Reads.Should().HaveCount(reads);

    [Theory]
    [InlineData("")]
    [InlineData("Name,Price\nSalt,3\n")]
    [InlineData("\"never closed")]
    public void Another_file_is_refused(string text) => ReadingExport.Read(text).Should().BeNull();
}
