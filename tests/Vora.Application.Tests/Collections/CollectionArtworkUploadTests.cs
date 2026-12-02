using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Collections;
using Vora.Application.FileSystem;
using Vora.Application.Net;
using Vora.Application.Settings;
using Vora.Domain.Entities.Collections;
using Vora.Domain.Enums;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Collections;

public sealed class CollectionArtworkUploadTests : IDisposable
{
    private const string Prefix = "/api/artwork/custom/";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vora-collection-upload-" + Guid.NewGuid().ToString("N"));
    private readonly ICollectionRepository _repository = Substitute.For<ICollectionRepository>();
    private readonly Guid _collectionId = Guid.NewGuid();

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private CollectionArtworkService Service() => new(
        _repository,
        Options.Create(new StoragePathsOptions { CustomArtwork = _folder }),
        Array.Empty<IArtworkProvider>(),
        Array.Empty<IMetadataProvider>(),
        Substitute.For<ISafeImageDownloader>(),
        NullLogger<CollectionArtworkService>.Instance);

    private static byte[] Png()
    {
        using var image = new Image<Rgba32>(2, 3);
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    private static byte[] Jpeg()
    {
        using var image = new Image<Rgba32>(2, 3);
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return stream.ToArray();
    }

    private Task<string> UploadAsync(byte[] bytes, string clientName) =>
        Service().UploadAsync(_collectionId, new UploadedFile(new MemoryStream(bytes), clientName), ArtworkKind.Poster);

    [Fact]
    public async Task A_file_that_is_not_an_image_is_refused_and_nothing_is_written()
    {
        var upload = () => UploadAsync(Encoding.UTF8.GetBytes("<script>alert(1)</script>"), "poster.jpg");

        await upload.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not a supported image*");
        Directory.EnumerateFileSystemEntries(_folder).Should().BeEmpty();
        await _repository.DidNotReceive().AddCollectionArtworkAsync(Arg.Any<CollectionArtwork>());
    }

    [Theory]
    [InlineData("poster.png")]
    [InlineData("poster.jpg")]
    [InlineData("poster.jpg:stream")]
    [InlineData("<>|?.png ")]
    [InlineData("..\\..\\poster")]
    [InlineData("")]
    public async Task A_png_is_saved_as_a_png_whatever_the_client_called_it(string clientName)
    {
        var bytes = Png();

        var url = await UploadAsync(bytes, clientName);

        url.Should().StartWith(Prefix + $"coll_{_collectionId}_poster_").And.EndWith(".png");
        var saved = Directory.EnumerateFiles(_folder).Should().ContainSingle().Subject;
        Path.GetFileName(saved).Should().Be(url[Prefix.Length..]);
        File.ReadAllBytes(saved).Should().Equal(bytes);
        await _repository.Received(1).AddCollectionArtworkAsync(Arg.Is<CollectionArtwork>(a => a.Url == url && a.IsUserUploaded && a.CollectionId == _collectionId));
    }

    [Theory]
    [InlineData("poster.png")]
    [InlineData("poster.JPG ")]
    [InlineData("poster")]
    public async Task A_jpeg_is_saved_as_a_jpg_whatever_the_client_called_it(string clientName)
    {
        var url = await UploadAsync(Jpeg(), clientName);

        url.Should().EndWith(".jpg");
        File.Exists(Path.Combine(_folder, url[Prefix.Length..])).Should().BeTrue();
    }
}
