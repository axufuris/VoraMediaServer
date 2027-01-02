using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Analysis;
using Vora.Application.Books.Files;
using Vora.Application.Books.Reading;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Downloads;
using Vora.Application.Media;
using Vora.Application.Tests.Books.Files.Epub;

namespace Vora.Application.Tests.Downloads;

public sealed class OfflinePackagesTests : IDisposable
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(60);
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-offline-").FullName;
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IEbookOpener _opener = Substitute.For<IEbookOpener>();
    private readonly IComicPageManager _comics = Substitute.For<IComicPageManager>();
    private readonly IBookPageManager _bookPages = Substitute.For<IBookPageManager>();
    private readonly Guid _title = Guid.NewGuid();
    private readonly Guid _file = Guid.NewGuid();
    private readonly Guid _profile = Guid.NewGuid();
    private readonly OfflinePackages _packages;

    public OfflinePackagesTests()
    {
        var services = new ServiceCollection().AddScoped(_ => _notifier).AddScoped(_ => _opener).AddScoped(_ => _comics).AddScoped(_ => _bookPages).BuildServiceProvider();
        _packages = new OfflinePackages(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<OfflinePackages>.Instance);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Made => Path.Combine(_folder, "offline");

    private OfflinePackageOrder Order(string name = "a-1") => new(Made, name, _profile, _title);

    private static OfflinePackageWriter Write(string text, Task? after = null) => async (_, package, token) =>
    {
        if (after != null) await after;
        await using var entry = package.CreateEntry("a.txt").Open();
        await entry.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text), token);
    };

    private ZipArchive Open(OfflinePackageAnswer answer)
    {
        answer.Problem.Should().BeNull();
        return ZipFile.OpenRead(Path.Combine(Made, answer.Package?.FileName ?? string.Empty));
    }

    private static string Text(ZipArchive zip, string name)
    {
        using var reader = new StreamReader(zip.GetEntry(name)?.Open() ?? Stream.Null);
        return reader.ReadToEnd();
    }

    [Fact]
    public async Task A_package_is_made_once_and_announced()
    {
        var first = await _packages.GetAsync(Order(), Write("one"), Long, Token);
        var second = await _packages.GetAsync(Order(), Write("two"), Long, Token);

        second.Should().Be(first);
        using (var zip = Open(second)) Text(zip, "a.txt").Should().Be("one");
        Directory.GetFiles(Made).Should().ContainSingle();
        await _notifier.Received(1).NotifyDownloadReadyAsync(_profile, OfflineKind.Media, _title);
    }

    [Fact]
    public async Task A_slow_package_answers_that_it_is_being_made_and_goes_on()
    {
        var gate = new TaskCompletionSource();

        (await _packages.GetAsync(Order(), Write("one", gate.Task), TimeSpan.Zero, Token)).IsWorking.Should().BeTrue();
        gate.SetResult();

        using var zip = Open(await _packages.GetAsync(Order(), Write("two"), Long, Token));
        Text(zip, "a.txt").Should().Be("one");
    }

    [Fact]
    public async Task A_book_that_cannot_be_read_says_why_and_is_tried_again_the_next_time()
    {
        OfflinePackageWriter locked = (_, _, _) => throw new BookFileException(BookFileProblem.Protected, "This book is copy-protected.");

        (await _packages.GetAsync(Order(), locked, Long, Token)).Problem.Should().Be("This book is copy-protected.");
        Directory.GetFiles(Made).Should().BeEmpty();
        (await _packages.GetAsync(Order(), Write("one"), Long, Token)).Package.Should().NotBeNull();
    }

    [Fact]
    public async Task Old_packages_go_when_a_new_one_is_made_and_only_package_names_are_found()
    {
        var old = (await _packages.GetAsync(Order("old"), Write("one"), Long, Token)).Package?.FileName ?? string.Empty;
        File.SetLastWriteTimeUtc(Path.Combine(Made, old), DateTime.UtcNow - OfflinePackages.KeptFor - TimeSpan.FromHours(1));
        File.WriteAllText(Path.Combine(_folder, "secret.zip"), "x");

        var fresh = (await _packages.GetAsync(Order("new"), Write("two"), Long, Token)).Package?.FileName ?? string.Empty;

        _packages.Find(Made, old).Should().BeNull();
        _packages.Find(Made, fresh).Should().Be(Path.Combine(Made, fresh));
        _packages.Find(Made, "../secret.zip").Should().BeNull();
    }

    [Fact]
    public async Task An_ebook_package_holds_the_cleaned_pages_under_the_names_the_manifest_gives()
    {
        var path = Path.Combine(_folder, "a.epub");
        File.WriteAllBytes(path, EpubBuilder.Narrated([1, 2, 3], [4, 5, 6]).Build());
        var book = Ebook.Open(path);
        _opener.OpenAsync(_title, _file, Arg.Any<CancellationToken>()).Returns(book);
        _opener.ReadAsync(book, Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(book.Read(call.ArgAt<string>(1), Token)));

        using var zip = Open(await _packages.GetAsync(Order(), OfflineBookPackages.Ebook(_title, _file), Long, Token));

        using var manifest = JsonDocument.Parse(Text(zip, "manifest.json"));
        var pages = manifest.RootElement.GetProperty("readingOrder").EnumerateArray().Select(link => Uri.UnescapeDataString(link.GetProperty("href").GetString() ?? string.Empty)).ToList();
        pages.Should().NotBeEmpty();
        zip.Entries.Select(e => e.FullName).Should().Contain(pages).And.Contain("positions.json").And.NotContain(name => name.EndsWith(".mp3"));
        Text(zip, "manifest.json").Should().NotContain("narration");
    }

    [Fact]
    public async Task The_same_ebook_makes_the_same_bytes()
    {
        var path = Path.Combine(_folder, "a.epub");
        File.WriteAllBytes(path, new EpubBuilder().Build());
        var book = Ebook.Open(path);
        _opener.OpenAsync(_title, _file, Arg.Any<CancellationToken>()).Returns(book);
        _opener.ReadAsync(book, Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(book.Read(call.ArgAt<string>(1), Token)));
        var write = OfflineBookPackages.Ebook(_title, _file);

        var first = (await _packages.GetAsync(Order(), write, Long, Token)).Package;
        File.Delete(Path.Combine(Made, first?.FileName ?? string.Empty));

        (await _packages.GetAsync(Order(), write, Long, Token)).Package.Should().Be(first);
    }

    [Fact]
    public async Task A_comic_package_points_every_page_at_its_own_picture()
    {
        var pages = new ComicPagesVM
        {
            Pages = [new ComicPageVM { Index = 0, SmallUrl = "/api/comics/pages/tok/0?w=800", LargeUrl = "/api/comics/pages/tok/0?w=3200", PanelsUrl = "/p" }, new ComicPageVM { Index = 1, LargeUrl = "/api/comics/pages/tok/1" }]
        };
        _comics.GetPagesAsync(_title, _file, null, 0, MediaAccessFilter.Everything, false, Arg.Any<CancellationToken>()).ReturnsForAnyArgs(new ComicPagesAnswer(pages, null));
        _comics.OpenPageAsync("tok", 0, 3200, null, Arg.Any<CancellationToken>()).Returns(new ComicPageImage(new MemoryStream([7]), "image/webp"));
        _comics.OpenPageAsync("tok", 1, null, null, Arg.Any<CancellationToken>()).Returns(new ComicPageImage(new MemoryStream([8]), "image/jpeg"));
        _comics.GetPanelsAsync("tok", 0, false, Arg.Any<CancellationToken>()).Returns(new ComicPanelsVM());

        using var zip = Open(await _packages.GetAsync(Order(), OfflineBookPackages.Comic(_title, _file), Long, Token));

        zip.Entries.Select(e => e.FullName).Should().BeEquivalentTo("pages/0000.webp", "pages/0001.jpg", "pages.json", "panels.json");
        using var saved = JsonDocument.Parse(Text(zip, "pages.json"));
        saved.RootElement.GetProperty("pages").EnumerateArray().Select(p => p.GetProperty("largeUrl").GetString()).Should().Equal("pages/0000.webp", "pages/0001.jpg");
        Text(zip, "pages.json").Should().NotContain("/api/");
        using var panels = JsonDocument.Parse(Text(zip, "panels.json"));
        panels.RootElement.EnumerateObject().Select(p => p.Name).Should().Equal("0");
    }

    [Fact]
    public async Task A_pdf_is_packed_as_its_pages_with_its_contents()
    {
        var pages = new BookPagesVM
        {
            Pages = [new BookPageImageVM { Index = 0, LargeUrl = "/api/books/pages/tok/0?w=1600", ZoomUrl = "/api/books/pages/tok/0?w=3200" }, new BookPageImageVM { Index = 1, LargeUrl = "/api/books/pages/tok/1?w=1600" }],
            Contents = [new BookContentsEntryVM { Title = "One", PageIndex = 1 }]
        };
        _bookPages.GetPagesAsync(_title, _file, null, null, MediaAccessFilter.Everything, Arg.Any<CancellationToken>()).Returns(new BookPagesAnswer(pages, null));
        _bookPages.OpenPageAsync("tok", 0, 1600, Arg.Any<CancellationToken>()).Returns(new ComicPageImage(new MemoryStream([7]), "image/webp"));

        using var zip = Open(await _packages.GetAsync(Order(), OfflineBookPackages.BookPages(_title, _file), Long, Token));

        zip.Entries.Select(e => e.FullName).Should().BeEquivalentTo("pages/0000.webp", "pages.json");
        using var saved = JsonDocument.Parse(Text(zip, "pages.json"));
        saved.RootElement.GetProperty("pages").EnumerateArray().Select(p => p.GetProperty("zoomUrl").GetString()).Should().Equal("pages/0000.webp", "");
        saved.RootElement.GetProperty("contents")[0].GetProperty("title").GetString().Should().Be("One");
        Text(zip, "pages.json").Should().NotContain("/api/");
    }
}
