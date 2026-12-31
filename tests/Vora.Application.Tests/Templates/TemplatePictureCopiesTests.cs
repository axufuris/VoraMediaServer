using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Templates;

namespace Vora.Application.Tests.Templates;

public sealed class TemplatePictureCopiesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-copies-" + Guid.NewGuid().ToString("N"));
    private readonly TemplatePictureCopies _copies;

    private string Assets => Path.Combine(_root, "data", "snow", "assets");
    private string Cache => Path.Combine(_root, "cache");

    public TemplatePictureCopiesTests()
    {
        Directory.CreateDirectory(Assets);
        File.WriteAllText(Path.Combine(_root, "data", "snow", "manifest.json"), """{"id":"snow","name":"Snow","version":"1.0.0","tokens":{"colors":{}}}""");
        var bundles = new ClientTemplateBundleLoader([Path.Combine(_root, "data")], NullLogger<ClientTemplateBundleLoader>.Instance);
        _copies = new TemplatePictureCopies(Cache, bundles, NullLogger<TemplatePictureCopies>.Instance);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(int width, int height, string name = "snow.png")
    {
        var path = Path.Combine(Assets, name);
        using var image = new Image<Rgba32>(width, height, new Rgba32(10, 20, 30));
        image.Save(path);
        return path;
    }

    [Fact]
    public async Task A_large_picture_is_sent_as_a_smaller_copy_and_kept_as_it_is()
    {
        var picture = Write(4000, 2250);
        var before = await File.ReadAllBytesAsync(picture, TestContext.Current.CancellationToken);

        var copy = await _copies.GetAsync("snow", picture);

        copy.Should().StartWith(Cache).And.EndWith(".jpg");
        (await Image.IdentifyAsync(copy, TestContext.Current.CancellationToken)).Size.Should().Be(new Size(2560, 1440));
        (await File.ReadAllBytesAsync(picture, TestContext.Current.CancellationToken)).Should().Equal(before);
        (await _copies.GetAsync("snow", picture)).Should().Be(copy);
    }

    [Fact]
    public async Task A_picture_that_is_small_enough_is_sent_as_it_is()
    {
        var picture = Write(2560, 1440);

        (await _copies.GetAsync("snow", picture)).Should().Be(picture);
        Directory.Exists(Cache).Should().BeFalse();
    }

    [Fact]
    public async Task A_replaced_picture_gets_a_new_copy_and_the_old_ones_go()
    {
        var first = await _copies.GetAsync("snow", Write(4000, 2250));
        var removedTemplate = Directory.CreateDirectory(Path.Combine(Cache, "gone")).FullName;

        var second = await _copies.GetAsync("snow", Write(3000, 3000));

        second.Should().NotBe(first);
        File.Exists(first).Should().BeFalse();
        Directory.Exists(removedTemplate).Should().BeFalse();
    }

    [Fact]
    public async Task A_soft_copy_is_small_and_blurred_and_lives_beside_the_other_one()
    {
        var picture = Path.Combine(Assets, "edge.png");
        using (var image = new Image<Rgba32>(4000, 2000, new Rgba32(0, 0, 0)))
        {
            image.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++) rows.GetRowSpan(y)[2000..].Fill(new Rgba32(255, 255, 255));
            });
            await image.SaveAsync(picture, TestContext.Current.CancellationToken);
        }

        var soft = await _copies.GetSoftAsync("snow", picture);
        var plain = await _copies.GetAsync("snow", picture);

        soft.Should().NotBe(plain);
        (await _copies.GetSoftAsync("snow", picture)).Should().Be(soft);
        using var copy = await Image.LoadAsync<Rgba32>(soft, TestContext.Current.CancellationToken);
        copy.Size.Should().Be(new Size(480, 240));
        copy[240, 120].R.Should().BeInRange(90, 165);
        copy[5, 120].R.Should().BeLessThan(10);
        copy[474, 120].R.Should().BeGreaterThan(245);
    }

    [Fact]
    public async Task A_file_that_is_not_a_picture_is_sent_as_it_is()
    {
        var broken = Path.Combine(Assets, "broken.jpg");
        await File.WriteAllTextAsync(broken, "not a picture", TestContext.Current.CancellationToken);

        (await _copies.GetAsync("snow", broken)).Should().Be(broken);
    }
}
