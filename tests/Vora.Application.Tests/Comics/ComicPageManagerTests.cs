using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Comics;
using Vora.Application.Comics.Pdf;
using Vora.Application.Media;
using Vora.Application.Streaming;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Comics;

public sealed class ComicPageManagerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-pages-").FullName;
    private readonly IComicRepository _comics = Substitute.For<IComicRepository>();
    private readonly Guid _issue = Guid.NewGuid();
    private readonly Guid _file = Guid.NewGuid();
    private readonly ComicPageManager _manager;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ComicPageManagerTests()
    {
        var signer = new StreamingTokenSigner(Microsoft.Extensions.Options.Options.Create(new Application.Auth.JwtOptions { SecretKey = new string('k', 64) }), NullLogger<StreamingTokenSigner>.Instance);
<<<<<<< HEAD
        var reader = new ComicReader(new ComicPageCache(Path.Combine(_root, "cache"), 100_000_000, NullLogger<ComicPageCache>.Instance), Substitute.For<IPdfPages>());
=======
        var reader = new ComicReader(new ComicPageCache(Path.Combine(_root, "cache"), 100_000_000, NullLogger<ComicPageCache>.Instance), Substitute.For<IPdfPages>(), Substitute.For<IAvifDecoder>());
>>>>>>> b903d818833bb7da1d300957a97d61fd3e292fe4
        _comics.GetFactsAsync(_issue, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new ComicFacts(_issue, Guid.NewGuid(), 3, ComicDirection.LeftToRight));
        _manager = new ComicPageManager(_comics, reader, signer, NullLogger<ComicPageManager>.Instance);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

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
    public async Task A_page_comes_in_three_sizes_and_is_never_enlarged()
    {
        Keep(("1.png", Png(2000, 3000)), ("2.png", Png(300, 450)));

        var pages = (await _manager.GetPagesAsync(_issue, null, null, 1, new MediaAccessFilter(), Token)).Pages;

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

        var page = (await _manager.GetPagesAsync(_issue, null, 2048, 0, new MediaAccessFilter(), Token)).Pages?.Pages.Single();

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

        var pages = (await _manager.GetPagesAsync(_issue, null, 2048, 0, new MediaAccessFilter(), Token)).Pages?.Pages ?? [];

        pages.Should().HaveCount(2);
        foreach (var page in pages)
        {
            var (width, height) = await OpenAsync(page.LargeUrl);
            Math.Max(width, height).Should().BeInRange(1000, 2048);
        }
    }

    [Fact]
    public async Task A_changed_address_opens_nothing()
    {
        Keep(("1.png", Png(300, 450)));
        var url = (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), Token)).Pages?.Pages[0].SmallUrl ?? "";
        var token = url.Split('/')[4];

        (await _manager.OpenPageAsync(token, 0, 240, null, Token)).Should().NotBeNull();
        (await _manager.OpenPageAsync("x" + token, 0, 240, null, Token)).Should().BeNull();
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
        (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), Token)).WhyNot.Should().NotBeNullOrEmpty();

        File.Delete(path);
        (await _manager.GetPagesAsync(_issue, null, null, 0, new MediaAccessFilter(), Token)).WhyNot.Should().Be(ComicPageManager.FileIsGone);
        (await _manager.GetPagesAsync(Guid.NewGuid(), null, null, 0, new MediaAccessFilter(), Token)).Should().Be(new ComicPagesAnswer(null, null));
    }
}
