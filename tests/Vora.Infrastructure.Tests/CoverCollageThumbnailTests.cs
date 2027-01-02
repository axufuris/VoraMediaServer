using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Artwork;
using Vora.Application.Artwork.Collages;
using Vora.Application.Artwork.Drawn;
using Vora.Application.Net;
using Vora.Application.Settings;
using Vora.Infrastructure.Artwork;

namespace Vora.Infrastructure.Tests;

public sealed class CoverCollageThumbnailTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-collages-" + Guid.NewGuid().ToString("N"));
    private readonly ICoverCollages _collages = Substitute.For<ICoverCollages>();
    private readonly ArtworkThumbnailService _service;
    private readonly string _address = CoverCollageAddress.For([new(Guid.NewGuid(), "a"), new(Guid.NewGuid(), "b")]) ?? string.Empty;

    public CoverCollageThumbnailTests()
    {
        _service = new ArtworkThumbnailService(
            Substitute.For<ISafeImageDownloader>(),
            new RemoteImageRegistry(),
            Options.Create(new StoragePathsOptions { CustomArtwork = _root }),
            NullLogger<ArtworkThumbnailService>.Instance,
            Substitute.For<ILocalArtworkLocator>(),
            Substitute.For<IVoraPosterCatalog>(),
            Substitute.For<IDrawnCovers>(),
            _collages);
        Save("red.png", new Rgba32(220, 20, 20));
        Save("blue.png", new Rgba32(20, 20, 220));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Save(string name, Rgba32 color)
    {
        using var image = new Image<Rgba32>(200, 300, color);
        image.SaveAsPng(Path.Combine(_root, name));
    }

    private void Holds(params string[] names) =>
        _collages.FindAsync(_address, Arg.Any<CancellationToken>()).Returns(new CoverCollage(false, [.. names.Select(name => "/api/artwork/custom/" + name)]));

    private Task<string?> AskAsync() => _service.GetOrCreateThumbnailAsync(_address, 360, "poster", TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_collage_is_drawn_once_until_its_covers_change()
    {
        Holds("red.png", "blue.png");
        var file = Assert.IsType<string>(await AskAsync());
        var made = File.GetLastWriteTimeUtc(file);

        Image.Identify(file).Size.Should().Be(new Size(360, 540));
        (await AskAsync()).Should().Be(file);
        File.GetLastWriteTimeUtc(file).Should().Be(made);

        Holds("blue.png", "red.png");
        (await AskAsync()).Should().NotBeNull().And.NotBe(file);
    }

    [Fact]
    public async Task A_cover_that_is_gone_is_left_out_and_comes_back_with_its_file()
    {
        Holds("red.png", "late.png");
        var without = await AskAsync();
        Save("late.png", new Rgba32(20, 200, 20));

        without.Should().NotBeNull();
        (await AskAsync()).Should().NotBeNull().And.NotBe(without);
    }

    [Fact]
    public async Task No_covers_give_no_picture()
    {
        (await AskAsync()).Should().BeNull();
        Holds("gone.png");
        (await AskAsync()).Should().BeNull();
    }
}
