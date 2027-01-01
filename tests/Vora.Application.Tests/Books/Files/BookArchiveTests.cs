using System.Buffers.Binary;
using Vora.Application.Books.Files;

namespace Vora.Application.Tests.Books.Files;

public class BookArchiveTests
{
    private static BookFileProblem ProblemOf(Action action) => action.Should().Throw<BookFileException>().Which.Problem;

    private static BookArchive Open(byte[] zip, BookArchiveLimits? limits = null) => BookArchive.Open(new MemoryStream(zip), limits);

    [Fact]
    public void Reads_entries_by_name_in_any_case()
    {
        using var archive = Open(TestZip.Of(("OEBPS/One.xhtml", "one"), ("folder/", "")));

        archive.Entries.Should().Equal(new BookArchiveEntry("OEBPS/One.xhtml", 3));
        archive.ActualName("oebps/one.XHTML").Should().Be("OEBPS/One.xhtml");
        archive.ReadBytes("oebps/one.xhtml").Should().Equal("one"u8.ToArray());
        archive.Contains("two").Should().BeFalse();
        ProblemOf(() => archive.ReadBytes("two")).Should().Be(BookFileProblem.Damaged);
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("a/../../evil.txt")]
    [InlineData("..\\evil.txt")]
    public void Refuses_names_that_point_outside(string name) =>
        ProblemOf(() => Open(TestZip.Of((name, "x")))).Should().Be(BookFileProblem.UnsafeEntryName);

    [Fact]
    public void Refuses_too_many_entries()
    {
        var zip = TestZip.Of(Enumerable.Range(0, 12).Select(number => ($"{number}.txt", "x")).ToArray());

        ProblemOf(() => Open(zip, new BookArchiveLimits { MaxEntries = 11 })).Should().Be(BookFileProblem.TooManyEntries);
        Open(zip, new BookArchiveLimits { MaxEntries = 12 }).Dispose();
    }

    [Fact]
    public void Counts_the_zip64_directory_when_the_plain_one_hides_it()
    {
        var zip = TestZip.Of(Enumerable.Range(0, 12).Select(number => ($"{number}.txt", "x")).ToArray());
        var end = zip.Length - 22;
        var start = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(end + 16));
        var record = new byte[56];
        "PK\x06\x06"u8.CopyTo(record);
        BinaryPrimitives.WriteInt64LittleEndian(record.AsSpan(4), 44);
        BinaryPrimitives.WriteInt64LittleEndian(record.AsSpan(24), 12);
        BinaryPrimitives.WriteInt64LittleEndian(record.AsSpan(32), 12);
        BinaryPrimitives.WriteInt64LittleEndian(record.AsSpan(40), end - start);
        BinaryPrimitives.WriteInt64LittleEndian(record.AsSpan(48), start);
        var locator = new byte[20];
        "PK\x06\x07"u8.CopyTo(locator);
        BinaryPrimitives.WriteInt64LittleEndian(locator.AsSpan(8), end);
        BinaryPrimitives.WriteInt32LittleEndian(locator.AsSpan(16), 1);
        var tail = zip.AsSpan(end).ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(tail.AsSpan(8), ushort.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(tail.AsSpan(10), ushort.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(tail.AsSpan(16), 0);
        byte[] hidden = [.. zip.AsSpan(0, end), .. record, .. locator, .. tail];

        ProblemOf(() => Open(hidden, new BookArchiveLimits { MaxEntries = 11 })).Should().Be(BookFileProblem.TooManyEntries);
    }

    [Fact]
    public void Refuses_a_zip_bomb()
    {
        var bomb = TestZip.Of(("big.txt", new byte[9 * 1024 * 1024]));

        ProblemOf(() => Open(bomb)).Should().Be(BookFileProblem.TooCompressed);
    }

    [Fact]
    public void Refuses_entries_and_totals_over_the_limit()
    {
        var zip = TestZip.Of(("a", new byte[600]), ("b", new byte[600]));

        ProblemOf(() => Open(zip, new BookArchiveLimits { MaxEntryBytes = 500 })).Should().Be(BookFileProblem.TooLarge);
        ProblemOf(() => Open(zip, new BookArchiveLimits { MaxTotalBytes = 1000 })).Should().Be(BookFileProblem.TooLarge);
    }

    [Fact]
    public void Stops_reading_an_entry_that_unpacks_to_more_than_it_says()
    {
        var zip = TestZip.Of(("a.txt", new byte[5000]));
        var entry = zip.AsSpan().LastIndexOf("PK\x01\x02"u8);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(entry + 24), 10);

        using var archive = Open(zip);

        var act = () => archive.ReadBytes("a.txt");
        try
        {
            act().Length.Should().BeLessThanOrEqualTo(10);
        }
        catch (BookFileException ex)
        {
            ex.Problem.Should().BeOneOf(BookFileProblem.TooLarge, BookFileProblem.Damaged);
        }
    }

    [Fact]
    public void Refuses_a_file_cut_short()
    {
        var zip = TestZip.Of(("a.txt", "hello"));

        ProblemOf(() => Open(zip[..^30])).Should().Be(BookFileProblem.Damaged);
        ProblemOf(() => Open("PK\x03\x04"u8.ToArray())).Should().Be(BookFileProblem.Damaged);
    }

    [Fact]
    public void Reports_damaged_contents_as_a_damaged_book()
    {
        var zip = TestZip.Of(("a.txt", string.Concat(Enumerable.Range(0, 500).Select(number => number.ToString()))));
        zip.AsSpan(40, 60).Fill(0xFF);
        using var archive = Open(zip);

        ProblemOf(() => archive.ReadBytes("a.txt")).Should().Be(BookFileProblem.Damaged);
    }

    [Fact]
    public void Releases_the_file_when_it_is_refused()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "not a zip");
            ProblemOf(() => BookArchive.Open(path)).Should().Be(BookFileProblem.Damaged);
            using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
