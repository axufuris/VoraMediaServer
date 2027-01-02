using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SixLabors.ImageSharp;
using Vora.Application.Artwork;
using Vora.Application.Artwork.Drawn;
using Vora.Application.Net;
using Vora.Application.Settings;
using Vora.Infrastructure.Artwork;

namespace Vora.Infrastructure.Tests;

public sealed class DrawnCoverThumbnailTests : IDisposable
{
    private static readonly string Address = DrawnCoverAddress.For(Guid.NewGuid(), "Salt Road");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-drawn-covers-" + Guid.NewGuid().ToString("N"));
    private readonly IDrawnCovers _covers = Substitute.For<IDrawnCovers>();
    private readonly ArtworkThumbnailService _service;

    public DrawnCoverThumbnailTests() => _service = new ArtworkThumbnailService(
        Substitute.For<ISafeImageDownloader>(),
        new RemoteImageRegistry(),
        Options.Create(new StoragePathsOptions { CustomArtwork = _root }),
        NullLogger<ArtworkThumbnailService>.Instance,
        Substitute.For<ILocalArtworkLocator>(),
        Substitute.For<IVoraPosterCatalog>(),
        _covers,
        Substitute.For<Vora.Application.Artwork.Collages.ICoverCollages>());

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Task<string?> AskAsync(int width = 200) => _service.GetOrCreateThumbnailAsync(Address, width, "poster", TestContext.Current.CancellationToken);

    private void Holds(string title, string author) =>
        _covers.FindAsync(Address, Arg.Any<CancellationToken>()).Returns(new DrawnCover(DrawnCoverKind.EBook, title, null, author));

    [Fact]
    public async Task A_cover_is_drawn_once_at_the_size_asked_for()
    {
        Holds("Salt Road", "Mara Ellison");

        var file = Assert.IsType<string>(await AskAsync());
        var made = File.GetLastWriteTimeUtc(file);

        Image.Identify(file).Width.Should().Be(200);
        (await AskAsync()).Should().Be(file);
        File.GetLastWriteTimeUtc(file).Should().Be(made);
    }

    [Fact]
    public async Task A_corrected_author_draws_a_new_cover_under_the_same_address()
    {
        Holds("Salt Road", "Mara Elison");
        var before = await AskAsync();
        Holds("Salt Road", "Mara Ellison");

        (await AskAsync()).Should().NotBeNull().And.NotBe(before);
    }

    [Fact]
    public async Task A_title_that_is_gone_has_no_cover() => (await AskAsync()).Should().BeNull();
}
