using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.VideoPeople;
using Vora.Application.VideoPeople.Requests;

namespace Vora.Application.Tests.VideoPeople;

public class VideoPersonPictureTests
{
    private static byte[] Photo(int width, int height, Action<Image<Rgb24>>? change = null)
    {
        using var image = new Image<Rgb24>(width, height, Color.SteelBlue.ToPixel<Rgb24>());
        change?.Invoke(image);
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return stream.ToArray();
    }

    [Theory]
    [InlineData(1600, 900, 720)]
    [InlineData(300, 400, 300)]
    public void A_photo_is_cut_square_and_never_enlarged(int width, int height, int side)
    {
        var info = Image.Identify(VideoPersonPicture.Prepare(Photo(width, height), null));

        (info.Width, info.Height).Should().Be((side, side));
    }

    [Fact]
    public void A_photo_forgets_where_it_was_taken()
    {
        var photo = Photo(400, 400, image =>
        {
            image.Metadata.ExifProfile = new ExifProfile();
            image.Metadata.ExifProfile.SetValue(ExifTag.GPSLatitudeRef, "N");
        });

        Image.Identify(VideoPersonPicture.Prepare(photo, null)).Metadata.ExifProfile.Should().BeNull();
    }

    [Fact]
    public void The_part_picked_is_the_part_kept()
    {
        VideoPersonPicture.PartOf(1000, 500, new PictureCrop(0.5, 0.2, 0.25, 0.5)).Should().Be(new Rectangle(500, 100, 250, 250));
        VideoPersonPicture.PartOf(1000, 500, new PictureCrop(0.9, 0.9, 0.5, 0.5)).Should().Be(new Rectangle(900, 450, 100, 50));
        VideoPersonPicture.PartOf(1000, 500, new PictureCrop(double.NaN, 0, 1, 1)).Should().Be(new Rectangle(250, 0, 500, 500));
    }

    [Fact]
    public void Something_that_is_no_picture_is_refused() =>
        FluentActions.Invoking(() => VideoPersonPicture.Prepare([1, 2, 3], null)).Should().Throw<InvalidOperationException>();

    [Theory]
    [InlineData("/api/artwork/custom/person_a.jpg", true)]
    [InlineData("/api/artwork/custom/media_a.jpg", false)]
    [InlineData("/api/artwork/custom/person_/../../a.jpg", false)]
    [InlineData(null, false)]
    public void Only_a_persons_own_photo_can_be_removed(string? url, bool expected) =>
        (VideoPersonPhotoStore.PathOf(Path.GetTempPath(), url) != null).Should().Be(expected);
}
