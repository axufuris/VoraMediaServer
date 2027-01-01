using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Books.Files;
using Vora.Application.Comics;
using Vora.Application.Comics.Pdf;
using Vora.Application.Tests.Books.Files;

namespace Vora.Application.Tests.Comics;

public sealed class ComicReaderTests : IDisposable
{
    private static readonly byte[] InfoXml = "<ComicInfo><Series>Test Comic</Series><Number>7</Number><Pages><Page Image=\"0\" /><Page Image=\"1\" Type=\"FrontCover\" DoublePage=\"true\" /></Pages></ComicInfo>"u8.ToArray();

    private readonly string _folder = Directory.CreateTempSubdirectory("vora-comics-").FullName;
    private readonly IPdfPages _pdf = Substitute.For<IPdfPages>();

    private string CacheFolder => Path.Combine(_folder, "cache");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private ComicReader Reader(ComicLimits? limits = null, IPdfPages? pdf = null) =>
        new(new ComicPageCache(CacheFolder, 100_000_000, NullLogger<ComicPageCache>.Instance), pdf ?? _pdf, Substitute.For<IAvifDecoder>(), limits);

    private string Save(string name, byte[] content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static async Task<BookFileProblem> ProblemOf(Func<Task> act) => (await act.Should().ThrowAsync<BookFileException>()).Which.Problem;

    public static TheoryData<string, byte[]> EveryContainer()
    {
        (string, byte[])[] files = [("page10.png", Png(60, 90)), ("page2.png", Png(120, 90)), ("page1.png", Png(60, 90)), ("ComicInfo.xml", InfoXml)];
        return new TheoryData<string, byte[]>
        {
            { "a.cbz", TestComics.Zip(files) },
            { "a.cbt", TestComics.Tar(files) },
            { "a.cb7", TestComics.SolidSevenZip },
            { "plain5.cbr", TestComics.Rar5 },
            { "solid5.cbr", TestComics.SolidRar5 },
            { "solid4.cbr", TestComics.SolidRar4 },
            { "misnamed.cbr", TestComics.Zip(files) }
        };
    }

    [Theory]
    [MemberData(nameof(EveryContainer), DisableDiscoveryEnumeration = true)]
    public async Task Every_container_gives_its_pages_in_natural_order(string name, byte[] content)
    {
        var path = Save(name, content);
        var reader = Reader();

        var book = await reader.ReadAsync(path, Token);
        var pages = await reader.GetPagesAsync(path, Token);

        book.PageCount.Should().Be(3);
        book.Info!.Series.Should().Be("Test Comic");
        book.Info.Number.Should().Be("7");
        pages.Select(page => page.Name).Should().Equal("page1.png", "page2.png", "page10.png");
        pages.Select(page => (page.Width, page.Height)).Should().Equal((60, 90), (120, 90), (60, 90));
        pages.Select(page => page.IsDoublePage).Should().Equal(false, true, false);
        for (var i = 0; i < 3; i++)
        {
            using var page = (await reader.GetPageAsync(path, i, null, cancellationToken: Token))!;
            page.MediaType.Should().Be("image/png");
            (await Image.IdentifyAsync(page.Content, Token)).Width.Should().Be(pages[i].Width);
        }
        (await reader.GetPageAsync(path, 3, null, cancellationToken: Token)).Should().BeNull();
        (await reader.GetPageAsync(path, -1, null, cancellationToken: Token)).Should().BeNull();
    }

    [Theory]
    [InlineData("a.cb7", false)]
    [InlineData("a.cbr", true)]
    public async Task Archives_that_need_a_password_are_refused(string name, bool rar)
    {
        var path = Save(name, rar ? TestComics.LockedRar5 : TestComics.LockedSevenZip);

        (await ProblemOf(() => Reader().ReadAsync(path, Token))).Should().Be(BookFileProblem.Protected);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Archives_cut_short_or_changed_are_refused_or_read_without_another_kind_of_error(int which)
    {
        var whole = new[] { TestComics.SolidSevenZip, TestComics.Rar5, TestComics.SolidRar5, TestComics.SolidRar4 }[which];
        var random = new Random(7);
        for (var i = 0; i < 60; i++)
        {
            var broken = i % 2 == 0 ? whole[..random.Next(20, whole.Length)] : whole.ToArray();
            if (i % 2 == 1) for (var j = 0; j < 4; j++) broken[random.Next(10, broken.Length)] = (byte)random.Next(256);
            var path = Save($"{i}.cbr", broken);
            var reader = Reader();
            try
            {
                foreach (var page in await reader.GetPagesAsync(path, Token))
                {
                    using var image = await reader.GetPageAsync(path, page.Index, 240, cancellationToken: Token);
                }
            }
            catch (BookFileException)
            {
            }
        }
    }

    [Fact]
    public async Task Pages_are_resized_to_the_next_width_step_and_kept()
    {
        var path = Save("a.cbz", TestComics.Zip(("1.jpg", TestPictures.Jpeg(1000, 1500))));
        var reader = Reader();

        using var first = (await reader.GetPageAsync(path, 0, 300, cancellationToken: Token))!;
        using var second = (await reader.GetPageAsync(path, 0, 400, cancellationToken: Token))!;

        first.MediaType.Should().Be("image/jpeg");
        (await Image.IdentifyAsync(first.Content, Token)).Size.Should().Be(new Size(480, 720));
        second.Content.Should().BeOfType<FileStream>();
        Directory.GetFiles(CacheFolder, "*.page", SearchOption.AllDirectories).Should().ContainSingle();
    }

    [Theory]
    [InlineData("a.cbz")]
    [InlineData("a.cbt")]
    public async Task Pages_are_measured_however_late_in_the_picture_their_size_comes(string name)
    {
        int[] notes = [0, 1, 5, 0, 1, 5, 0];
        var files = notes.Select((count, i) => ($"{i}.jpg", WithNotes(TestPictures.Jpeg(100 + i, 150), count))).ToArray();
        var path = Save(name, name.EndsWith("cbt") ? TestComics.Tar(files) : TestComics.Zip(files));

        var pages = await Reader().GetPagesAsync(path, Token);

        pages.Select(page => (page.Width, page.Height)).Should().Equal(notes.Select((_, i) => (100 + i, 150)));
    }

    private static byte[] WithNotes(byte[] jpeg, int count)
    {
        byte[] note = [0xFF, 0xFE, 0xEA, 0x62, .. new byte[60_000]];
        return [.. jpeg[..2], .. Enumerable.Repeat(note, count).SelectMany(bytes => bytes), .. jpeg[2..]];
    }

    [Fact]
    public async Task A_page_is_never_made_larger()
    {
        var picture = TestPictures.Jpeg(600, 900);
        var path = Save("a.cbz", TestComics.Zip(("1.jpg", picture)));

        using var page = (await Reader().GetPageAsync(path, 0, 2000, cancellationToken: Token))!;

        using var content = new MemoryStream();
        await page.Content.CopyToAsync(content, Token);
        content.ToArray().Should().Equal(picture);
    }

    [Fact]
    public async Task A_turned_picture_is_measured_and_drawn_upright()
    {
        using var image = new Image<Rgb24>(900, 600);
        image.Metadata.ExifProfile = new ExifProfile();
        image.Metadata.ExifProfile.SetValue(ExifTag.Orientation, (ushort)6);
        using var turned = new MemoryStream();
        await image.SaveAsJpegAsync(turned, Token);
        var path = Save("a.cbz", TestComics.Zip(("1.jpg", turned.ToArray())));
        var reader = Reader();

        (await reader.GetPagesAsync(path, Token))[0].Should().BeEquivalentTo(new { Width = 600, Height = 900, IsDoublePage = false });
        using var page = (await reader.GetPageAsync(path, 0, 240, cancellationToken: Token))!;
        (await Image.IdentifyAsync(page.Content, Token)).Size.Should().Be(new Size(240, 360));
    }

    [Fact]
    public async Task The_cover_is_the_one_the_comic_names()
    {
        var path = Save("a.cbz", TestComics.Zip(("1.png", Png(60, 90)), ("2.png", Png(70, 90)), ("ComicInfo.xml", InfoXml)));
        var reader = Reader();

        (await reader.ReadAsync(path, Token)).CoverIndex.Should().Be(1);
        using var cover = await reader.GetCoverAsync(path, null, cancellationToken: Token);
        (await Image.IdentifyAsync(cover.Content, Token)).Width.Should().Be(70);
    }

    [Fact]
    public async Task Files_that_are_not_pages_are_left_out()
    {
        var path = Save("a.cbz", TestComics.Zip(
            ("Issue/2.png", Png(60, 90)), ("Issue/1.PNG", Png(60, 90)), ("__MACOSX/Issue/._1.png", [1]), (".thumbs/1.png", [1]),
            ("Issue/Thumbs.db", [1]), ("notes.txt", [1]), ("other.cbz", [1])));

        var pages = await Reader().GetPagesAsync(path, Token);

        pages.Select(page => page.Name).Should().Equal("Issue/1.PNG", "Issue/2.png");
    }

    [Fact]
    public async Task A_changed_file_gives_its_new_pages()
    {
        var path = Save("a.cbz", TestComics.Zip(("1.jpg", TestPictures.Jpeg(1000, 1500))));
        var reader = Reader();
        (await reader.GetPageAsync(path, 0, 240, cancellationToken: Token))!.Dispose();

        Save("a.cbz", TestComics.Zip(("1.jpg", TestPictures.Jpeg(1000, 1000)), ("2.jpg", TestPictures.Jpeg())));

        (await reader.ReadAsync(path, Token)).PageCount.Should().Be(2);
        using var page = (await reader.GetPageAsync(path, 0, 240, cancellationToken: Token))!;
        (await Image.IdentifyAsync(page.Content, Token)).Height.Should().Be(240);
    }

    [Fact]
    public async Task Entry_names_that_point_outside_the_archive_are_refused()
    {
        var zip = Save("a.cbz", TestComics.Zip(("../../1.png", Png(60, 90))));
        var tar = Save("a.cbt", TestComics.Tar(("../../1.png", Png(60, 90))));

        (await ProblemOf(() => Reader().ReadAsync(zip, Token))).Should().Be(BookFileProblem.UnsafeEntryName);
        (await ProblemOf(() => Reader().ReadAsync(tar, Token))).Should().Be(BookFileProblem.UnsafeEntryName);
    }

    [Fact]
    public async Task Too_many_files_pages_or_bytes_are_refused()
    {
        var files = Enumerable.Range(0, 5).Select(i => ($"{i}.png", Png(60, 90))).ToArray();
        var zip = Save("a.cbz", TestComics.Zip(files));
        var tar = Save("a.cbt", TestComics.Tar(files));
        var rar = Save("a.cbr", TestComics.Rar5);

        foreach (var path in new[] { zip, tar })
        {
            (await ProblemOf(() => Reader(new ComicLimits { MaxEntries = 4 }).ReadAsync(path, Token))).Should().Be(BookFileProblem.TooManyEntries);
            (await ProblemOf(() => Reader(new ComicLimits { MaxPages = 4 }).ReadAsync(path, Token))).Should().Be(BookFileProblem.TooManyEntries);
        }
        foreach (var path in new[] { zip, tar, rar })
        {
            (await ProblemOf(() => Reader(new ComicLimits { MaxPageBytes = 20 }).ReadAsync(path, Token))).Should().Be(BookFileProblem.TooLarge);
            (await ProblemOf(() => Reader(new ComicLimits { MaxTotalBytes = 300 }).ReadAsync(path, Token))).Should().Be(BookFileProblem.TooLarge);
        }
        (await ProblemOf(() => Reader(new ComicLimits { MaxEntries = 2 }).ReadAsync(rar, Token))).Should().Be(BookFileProblem.TooManyEntries);
    }

    [Fact]
    public async Task A_zip_bomb_is_refused()
    {
        var path = Save("a.cbz", TestComics.Zip(("1.png", new byte[20_000_000])));

        (await ProblemOf(() => Reader().ReadAsync(path, Token))).Should().Be(BookFileProblem.TooCompressed);
    }

    [Fact]
    public async Task A_picture_claiming_a_huge_size_is_never_drawn()
    {
        var path = Save("a.cbz", TestComics.Zip(("1.png", TestPictures.PngClaiming(60_000, 60_000))));

        (await ProblemOf(() => Reader().GetPageAsync(path, 0, 240, cancellationToken: Token))).Should().Be(BookFileProblem.TooLarge);
    }

    [Fact]
    public async Task A_page_that_is_not_a_picture_is_listed_but_refused()
    {
        var path = Save("a.cbz", TestComics.Zip(("1.png", "not a picture"u8.ToArray()), ("2.jpg", TestPictures.Jpeg(800, 900)[..300])));
        var reader = Reader();

        (await reader.GetPagesAsync(path, Token))[0].IsReadable.Should().BeFalse();
        (await ProblemOf(() => reader.GetPageAsync(path, 0, 240, cancellationToken: Token))).Should().Be(BookFileProblem.Unsupported);
        (await ProblemOf(() => reader.GetPageAsync(path, 1, 240, cancellationToken: Token))).Should().Be(BookFileProblem.Damaged);
    }

    [Fact]
    public async Task Unsafe_details_are_ignored_and_the_pages_still_open()
    {
        var xml = "<!DOCTYPE x [<!ENTITY a SYSTEM \"file:///c:/windows/win.ini\">]><ComicInfo><Series>&a;</Series></ComicInfo>"u8.ToArray();
        var path = Save("a.cbz", TestComics.Zip(("1.png", Png(60, 90)), ("ComicInfo.xml", xml)));

        var book = await Reader().ReadAsync(path, Token);

        book.Info.Should().BeNull();
        book.PageCount.Should().Be(1);
    }

    [Fact]
    public async Task An_archive_without_pictures_is_refused()
    {
        var path = Save("a.cbz", TestComics.Zip(("notes.txt", [1])));

        (await ProblemOf(() => Reader().ReadAsync(path, Token))).Should().Be(BookFileProblem.NotABook);
    }

    [Fact]
    public async Task Many_readers_of_a_solid_archive_get_every_page()
    {
        var path = Save("a.cb7", TestComics.SolidSevenZip);
        var reader = Reader();

        await Task.WhenAll(Enumerable.Range(0, 30).Select(async i =>
        {
            using var page = (await reader.GetPageAsync(path, i % 3, i % 2 == 0 ? 240 : null, cancellationToken: Token))!;
            page.Content.Length.Should().BePositive();
        }));
    }

    [Fact]
    public async Task A_solid_archive_still_reads_when_the_cache_is_far_too_small()
    {
        var path = Save("a.cb7", TestComics.SolidSevenZip);
        var reader = new ComicReader(new ComicPageCache(CacheFolder, 1, NullLogger<ComicPageCache>.Instance), _pdf, Substitute.For<IAvifDecoder>());

        (await reader.GetPagesAsync(path, Token)).Should().OnlyContain(page => page.IsReadable);
        for (var i = 0; i < 3; i++) (await reader.GetPageAsync(path, i, 240, cancellationToken: Token))!.Dispose();
    }

    [Fact]
    public async Task Pdf_pages_are_drawn_once_at_the_step_asked_for()
    {
        var path = Save("a.pdf", TestComics.Pdf((612, 792), (1224, 792), (612, 792)));
        _pdf.GetSizesAsync(path, Arg.Any<CancellationToken>()).Returns([(612, 792), (1224, 792), (612, 792)]);
        _pdf.DrawAsync(path, 1, 800, Arg.Any<CancellationToken>()).Returns(TestPictures.Jpeg());
        var reader = Reader();

        var pages = await reader.GetPagesAsync(path, Token);
        (await reader.GetPageAsync(path, 1, 700, cancellationToken: Token))!.Dispose();
        (await reader.GetPageAsync(path, 1, 800, cancellationToken: Token))!.Dispose();

        pages.Select(page => page.IsDoublePage).Should().Equal(false, true, false);
        pages[0].Should().BeEquivalentTo(new { Width = 1700, Height = 2200 });
        await _pdf.Received(1).DrawAsync(path, 1, 800, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Pdf_pages_are_drawn_in_another_process()
    {
        var path = Save("Zażółć 漫画.pdf", TestComics.Pdf((300, 400), (600, 400)));
        var reader = Reader(pdf: new PdfPageProcess(PdfPageHostEntry.Options()));

        (await reader.GetPagesAsync(path, Token)).Should().HaveCount(2);
        using var page = (await reader.GetPageAsync(path, 0, 480, cancellationToken: Token))!;
        using var picture = await Image.LoadAsync<Rgb24>(page.Content, Token);
        picture.Size.Should().Be(new Size(480, 640));
        picture[100, 300].R.Should().BeGreaterThan(240);
        picture[100, 300].G.Should().BeLessThan(20);
        picture[400, 300].G.Should().BeGreaterThan(240);
    }

    [Fact]
    public async Task A_pdf_tells_its_title_author_and_contents()
    {
        var path = Save("a.pdf", TestComics.Pdf("Salt and Stone", "Ada Example", [("One", 0), ("Two", 2), ("Nowhere", 40)], (300, 400), (300, 400), (300, 400)));
        var plain = Save("b.pdf", TestComics.Pdf((300, 400)));
        var process = new PdfPageProcess(PdfPageHostEntry.Options());

        var facts = await process.GetFactsAsync(path, Token);
        facts.Should().BeEquivalentTo(new PdfFacts("Salt and Stone", "Ada Example", 3, [new PdfContentsEntry("One", 0, 0), new PdfContentsEntry("Two", 2, 0)]));
        (await process.GetFactsAsync(plain, Token)).Should().BeEquivalentTo(new PdfFacts(null, null, 1, []));
    }

    [Fact]
    public async Task A_broken_pdf_is_refused()
    {
        var whole = TestComics.Pdf((300, 400));
        var broken = Save("a.pdf", [.. whole[..60], .. new byte[200]]);

        (await ProblemOf(() => Reader(pdf: new PdfPageProcess(PdfPageHostEntry.Options())).ReadAsync(broken, Token))).Should().Be(BookFileProblem.Damaged);
    }

    [Fact]
    public async Task A_pdf_that_takes_too_long_or_too_much_memory_is_stopped()
    {
        var path = Save("a.pdf", TestComics.Pdf((300, 400)));
        var slow = new PdfPageProcess(PdfPageHostEntry.Options(PdfPageHostEntry.HangSwitch) with { TimeLimit = TimeSpan.FromSeconds(2) });
        var hungry = new PdfPageProcess(PdfPageHostEntry.Options(PdfPageHostEntry.FillMemorySwitch) with { MemoryLimitBytes = 300_000_000, TimeLimit = TimeSpan.FromMinutes(2) });
        var started = TimeProvider.System.GetTimestamp();

        (await ProblemOf(() => slow.GetSizesAsync(path, Token))).Should().Be(BookFileProblem.TooLarge);
        (await ProblemOf(() => hungry.GetSizesAsync(path, Token))).Should().Be(BookFileProblem.TooLarge);
        TimeProvider.System.GetElapsedTime(started).Should().BeLessThan(TimeSpan.FromSeconds(60));
    }

    private static byte[] Png(int width, int height)
    {
        using var image = new Image<Rgb24>(width, height, new Rgb24(20, 90, 160));
        using var output = new MemoryStream();
        image.SaveAsPng(output);
        return output.ToArray();
    }
}
