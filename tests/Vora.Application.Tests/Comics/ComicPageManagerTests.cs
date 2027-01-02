using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Comics;
using Vora.Application.Comics.Panels;
using Vora.Domain.Entities.Comics;
using Vora.Application.Comics.Pdf;
using Vora.Application.Comics.Text;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Logging;
using Vora.Application.Media;
using Vora.Application.Streaming;
using Vora.Application.Tests.Logging;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Comics;

public sealed class ComicPageManagerTests : IDisposable
{
    private readonly LogTap _log = new();
    private readonly string _root = Directory.CreateTempSubdirectory("vora-pages-").FullName;
    private readonly IComicRepository _comics = Substitute.For<IComicRepository>();
    private readonly Guid _issue = Guid.NewGuid();
    private readonly Guid _file = Guid.NewGuid();
    private readonly IComicPanelFinder _finder = Substitute.For<IComicPanelFinder>();
    private readonly List<ComicPageEdit> _edits = [];
    private readonly IComicTexts _texts = Substitute.For<IComicTexts>();
    private readonly IComicTextRepository _textReads = Substitute.For<IComicTextRepository>();
    private readonly ComicPageManager _manager;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ComicPageManagerTests()
    {
        var signer = new StreamingTokenSigner(Microsoft.Extensions.Options.Options.Create(new Application.Auth.JwtOptions { SecretKey = new string('k', 64) }), NullLogger<StreamingTokenSigner>.Instance);
        var cache = new ComicPageCache(Path.Combine(_root, "cache"), 100_000_000, NullLogger<ComicPageCache>.Instance);
        var reader = new ComicReader(cache, Substitute.For<IPdfPages>(), Substitute.For<IAvifDecoder>());
        _comics.GetFactsAsync(_issue, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new ComicFacts(_issue, Guid.NewGuid(), 3, ComicDirection.LeftToRight));
        var edits = Substitute.For<IComicPageEditRepository>();
        edits.ListAsync(_issue, Arg.Any<CancellationToken>()).Returns(_edits);
        _manager = new ComicPageManager(_comics, reader, new ComicPanels(reader, _finder, cache, NullLogger<ComicPanels>.Instance), _texts, _textReads, edits, signer, _log.Factory.CreateLogger<ComicPageManager>());
    }

    public void Dispose()
    {
        _log.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static byte[] Png(int width, int height)
    {
        using var image = new Image<Rgb24>(width, height);
        using var output = new MemoryStream();
        image.SaveAsPng(output);
        return output.ToArray();
    }

    private string Keep(params (string, byte[])[] pages)
    {
        var path = Path.Combine(_root, "a.cbz");
        File.WriteAllBytes(path, TestComics.Zip(pages));
        _comics.GetFilesAsync(_issue, Arg.Any<CancellationToken>()).Returns([new ComicFile(_file, path)]);
        return path;
    }

    private async Task<(int Width, int Height)> OpenAsync(string url)
    {
        var parts = url.Split('/', '?', '&', '=');
        string? After(string name) => Array.IndexOf(parts, name) is >= 0 and var at ? parts[at + 1] : null;
        var piece = After("piece") is { } number && After("of") is { } count ? new ComicPiece(int.Parse(number), int.Parse(count)) : null;
        var width = After("w") is { } w ? int.Parse(w) : (int?)null;
        using var page = await _manager.OpenPageAsync(parts[4], int.Parse(parts[5]), width, piece, Token);
        if (page == null) return default;
        using var image = await Image.LoadAsync(page.Content, Token);
        return (image.Width, image.Height);
    }

    [Fact]
    public async Task A_comic_that_cannot_be_opened_is_named_in_the_log()
    {
        File.WriteAllText(Keep(), "not an archive");

        (await _manager.GetPagesAsync(_issue, null, null, 0, MediaAccessFilter.Everything, false, Token)).Pages.Should().BeNull();

        var line = _log.Lines.Should().ContainSingle().Subject;
        line.Level.Should().Be(VoraLogLevel.Warning);
        line.Scope.Should().Be(new LogSubject { Item = "a.cbz", ItemId = _issue, Job = ReadingJobs.Reading });
    }

    [Fact]
    public async Task A_page_comes_in_three_sizes_and_is_never_enlarged()
    {
        Keep(("1.png", Png(2000, 3000)), ("2.png", Png(300, 450)));

        var pages = (await _manager.GetPagesAsync(_issue, null, null, 1, new MediaAccessFilter(), true, Token)).Pages;

        pages.Should().NotBeNull();
        pages?.StartPage.Should().Be(1);
        pages?.Pages.Should().HaveCount(2).And.OnlyContain(p => p.PieceUrls.Count == 0);
        (await OpenAsync(pages?.Pages[0].SmallUrl ?? "")).Width.Should().Be(240);
        (await OpenAsync(pages?.Pages[0].LargeUrl ?? "")).Width.Should().Be(1600);
        (await OpenAsync(pages?.Pages[1].LargeUrl ?? "")).Should().Be((300, 450));
    }

    [Fact]
    public async Task A_long_strip_is_cut_into_pieces_for_a_screen_that_cannot_draw_it_whole()
    {
        Keep(("1.png", Png(800, 9000)));

        var page = (await _manager.GetPagesAsync(_issue, null, 2048, 0, new MediaAccessFilter(), true, Token)).Pages?.Pages.Single();

        var heights = new List<int>();
        foreach (var url in page?.PieceUrls ?? [])
        {
            var (width, height) = await OpenAsync(url);
            width.Should().BeLessThanOrEqualTo(2048);
            height.Should().BeLessThanOrEqualTo(2048);
            heights.Add(height);
        }
        heights.Should().HaveCountGreaterThan(1);
        heights.Sum().Should().Be(9000);
    }

    [Fact]
    public async Task No_size_is_larger_than_a_screen_can_draw()
    {
        Keep(("1.png", Png(3000, 4500)), ("2.png", Png(6000, 4500)));

        var pages = (await _manager.GetPagesAsync(_issue, null, 2048, 0, new MediaAccessFilter(), true, Token)).Pages?.Pages ?? [];

        pages.Should().HaveCount(2);
        foreach (var page in pages)
        {
            var (width, height) = await OpenAsync(page.LargeUrl);
            Math.Max(width, height).Should().BeInRange(1000, 2048);
        }
    }

    private async Task<List<ComicPanelVM>?> PanelsAsync(string? url)
    {
        var parts = (url ?? "").Split('/', '?', '=');
        return (await _manager.GetPanelsAsync(parts[4], int.Parse(parts[5]), bool.Parse(parts[^1]), Token))?.Panels;
    }

    [Fact]
    public async Task Panels_come_in_reading_order_and_are_found_once()
    {
        Keep(("1.png", Png(600, 900)));
        _finder.Find(Arg.Any<Stream>()).Returns([new ComicPanel(0.5, 0, 0.5, 1), new ComicPanel(0, 0, 0.5, 1)]);
        var url = (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), true, Token)).Pages?.Pages[0].PanelsUrl;

        (await PanelsAsync(url))?.Select(panel => panel.Left).Should().Equal(0, 0.5);
        (await PanelsAsync(url?.Replace("false", "true")))?.Select(panel => panel.Left).Should().Equal(0.5, 0);
        _finder.Received(1).Find(Arg.Any<Stream>());
    }

    [Fact]
    public async Task Manga_asks_for_its_panels_from_right_to_left()
    {
        Keep(("1.png", Png(600, 900)));
        _comics.GetFactsAsync(_issue, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new ComicFacts(_issue, Guid.NewGuid(), 1, ComicDirection.RightToLeft));

        (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), true, Token)).Pages?.Pages[0].PanelsUrl.Should().EndWith("rightToLeft=true");
    }

    [Fact]
    public async Task Text_comes_panel_by_panel_in_reading_order()
    {
        Keep(("1.png", Png(600, 900)));
        _finder.Find(Arg.Any<Stream>()).Returns([new ComicPanel(0, 0, 0.5, 1), new ComicPanel(0.5, 0, 0.5, 1)]);
        _texts.AreOffered.Returns(true);
        ComicTextRegion[] regions = [
            new(ComicTextKind.Speech, new ComicPanel(0.6, 0.1, 0.2, 0.1), "second", null),
            new(ComicTextKind.Speech, new ComicPanel(0.1, 0.5, 0.2, 0.1), "first", null)];
        _texts.FindAsync(Arg.Any<string>(), 0, Arg.Any<CancellationToken>()).Returns(new ComicPageText(regions, true), new ComicPageText(regions, false));
        _texts.GetProgressAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<ComicPage>>(), Arg.Any<CancellationToken>()).Returns(new ComicTextProgress("print", 1, 1));
        var parts = ((await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), true, Token)).Pages?.Pages[0].TextUrl ?? "").Split('/');

        var found = (await _manager.GetTextAsync(parts[4], 0, false, Token))?.Regions;

        parts[^1].Should().Be("text?rightToLeft=false");
        found?.Select(region => (region.Text, region.Panel)).Should().Equal(("first", 0), ("second", 1));
        await _textReads.Received(1).SaveAsync(Arg.Is<ComicTextRead>(read => read.MediaPartId == _file && read.Fingerprint == "print" && read.PagesRead == 1 && read.Pages == 1), null, Arg.Any<CancellationToken>());

        (await _manager.GetTextAsync(parts[4], 0, true, Token))?.Regions.Select(region => region.Text).Should().Equal("second", "first");
        await _textReads.ReceivedWithAnyArgs(1).SaveAsync(new ComicTextRead(), null, Token);
    }

    [Fact]
    public async Task Text_stays_closed_to_someone_who_may_not_read_along()
    {
        Keep(("1.png", Png(600, 900)));
        _texts.AreOffered.Returns(true);
        var page = (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), false, Token)).Pages?.Pages[0];

        page?.TextUrl.Should().BeNull();
        var token = (page?.MediumUrl ?? "").Split('/')[4];
        (await _manager.GetPanelsAsync(token, 0, false, Token)).Should().NotBeNull();
        (await _manager.GetTextAsync(token, 0, false, Token)).Should().BeNull();
        await _texts.DidNotReceiveWithAnyArgs().FindAsync("", 0, Token);
    }

    [Fact]
    public async Task Text_is_not_offered_without_its_models()
    {
        Keep(("1.png", Png(600, 900)));

        var page = (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), true, Token)).Pages?.Pages[0];

        page?.TextUrl.Should().BeNull();
        (await _manager.GetTextAsync((page?.LargeUrl ?? "").Split('/')[4], 0, false, Token)).Should().BeNull();
    }

    [Fact]
    public async Task A_page_whose_panels_cannot_be_found_is_shown_whole()
    {
        Keep(("1.png", Png(600, 900)));
        _finder.Find(Arg.Any<Stream>()).Returns(_ => throw new InvalidImageContentException("broken"));
        var url = (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), true, Token)).Pages?.Pages[0].PanelsUrl;

        (await PanelsAsync(url)).Should().BeEmpty();
    }

    [Fact]
    public async Task Panels_set_by_hand_win_keep_their_order_and_can_be_none()
    {
        Keep(("1.png", Png(300, 400)), ("2.png", Png(300, 400)), ("3.png", Png(300, 400)), ("4.png", Png(300, 400)));
        _finder.Find(Arg.Any<Stream>()).Returns([new ComicPanel(0, 0, 1, 0.5), new ComicPanel(0, 0.5, 1, 0.5)]);
        ComicPageEdit Edit(string name, List<ComicPanel>? panels, int width = 300) => new() { ComicIssueId = _issue, PageName = name, PageWidth = width, PageHeight = 400, Panels = panels };
        _edits.AddRange([Edit("1.png", [new ComicPanel(0.5, 0, 0.5, 1), new ComicPanel(0, 0, 0.5, 1)]), Edit("2.png", []), Edit("3.png", [new ComicPanel(0, 0, 1, 1)], width: 999)]);

        var pages = (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), true, Token)).Pages?.Pages ?? [];

        pages.Select(page => page.IsEdited).Should().Equal(true, true, false, false);
        pages[1].PanelsUrl.Should().BeNull();
        (await PanelsAsync(pages[0].PanelsUrl))?.Select(panel => panel.Left).Should().Equal(0.5, 0);
        (await PanelsAsync(pages[2].PanelsUrl)).Should().HaveCount(2);
    }

    [Fact]
    public async Task Covers_strips_and_credits_have_no_panels()
    {
        Keep(("p1.png", Png(600, 900)), ("p2.png", Png(200, 900)), ("p3.png", Png(600, 900)), ("p4.png", Png(600, 900)), ("zz-thanks.png", Png(600, 900)));

        var pages = (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), true, Token)).Pages?.Pages ?? [];

        pages.Select(page => page.PanelsUrl != null).Should().Equal(false, false, true, true, false);
        pages.Select(page => page.IsCredits).Should().Equal(false, false, false, false, true);
    }

    [Fact]
    public async Task A_changed_address_opens_nothing()
    {
        Keep(("1.png", Png(300, 450)));
        var url = (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), true, Token)).Pages?.Pages[0].SmallUrl ?? "";
        var token = url.Split('/')[4];

        (await _manager.OpenPageAsync(token, 0, 240, null, Token)).Should().NotBeNull();
        (await _manager.OpenPageAsync("x" + token, 0, 240, null, Token)).Should().BeNull();
        (await _manager.GetPanelsAsync("x" + token, 0, false, Token)).Should().BeNull();
        (await _manager.GetPanelsAsync(token, 5, false, Token)).Should().BeNull();
        (await _manager.OpenPageAsync(token, 5, 240, null, Token)).Should().BeNull();
        (await _manager.OpenPageAsync(token, -1, 240, null, Token)).Should().BeNull();
        (await _manager.OpenPageAsync(token, 0, 240, new ComicPiece(3, 2), Token)).Should().BeNull();
        (await _manager.OpenPageAsync(token, 0, 240, new ComicPiece(0, 1_000_000), Token)).Should().BeNull();
    }

    [Fact]
    public async Task A_missing_or_broken_file_says_why()
    {
        var path = Keep(("1.png", Png(300, 450)));
        await File.WriteAllTextAsync(path, "not a comic", Token);
        (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), true, Token)).WhyNot.Should().NotBeNullOrEmpty();

        File.Delete(path);
        (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), true, Token)).WhyNot.Should().Be(ComicPageManager.FileIsGone);
        (await _manager.GetPagesAsync(Guid.NewGuid(), null, null, 0, new MediaAccessFilter(), true, Token)).Should().Be(new ComicPagesAnswer(null, null));
    }
}
