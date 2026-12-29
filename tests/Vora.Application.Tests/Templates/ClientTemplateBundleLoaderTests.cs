using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Templates;

namespace Vora.Application.Tests.Templates;

public sealed class ClientTemplateBundleLoaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-templates-" + Guid.NewGuid().ToString("N"));
    private string DataFolder => Path.Combine(_root, "data");
    private string AppFolder => Path.Combine(_root, "app");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static string Write(string folder, string id, string name = "Snow", string tokens = "{\"colors\":{\"accent500\":\"#ff0000\"}}", string extra = "")
    {
        var bundle = Path.Combine(folder, id);
        Directory.CreateDirectory(bundle);
        File.WriteAllText(Path.Combine(bundle, "manifest.json"),
            $"{{\"id\":\"{id}\",\"name\":\"{name}\",\"version\":\"1.0.0\",{extra}\"tokens\":{tokens}}}");
        return bundle;
    }

    private ClientTemplateBundleLoader Loader() => new([DataFolder, AppFolder], NullLogger<ClientTemplateBundleLoader>.Instance);

    [Fact]
    public void Templates_load_from_the_data_folder_and_the_app_folder()
    {
        Write(DataFolder, "snow");
        Write(AppFolder, "autumn");

        Loader().GetBundles().Select(b => b.Id).Should().BeEquivalentTo("snow", "autumn");
    }

    [Fact]
    public void The_data_folder_wins_when_both_hold_a_template()
    {
        Write(DataFolder, "snow", name: "Kept");
        Write(AppFolder, "snow", name: "Old");

        Loader().Get("snow")!.Name.Should().Be("Kept");
    }

    [Fact]
    public void No_folders_means_no_templates()
    {
        Loader().GetBundles().Should().BeEmpty();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"colors\":[]}")]
    [InlineData("{\"colors\":{\"accent500\":\"#ff00zz\"}}")]
    [InlineData("{\"colors\":{\"accent500\":\"tomato\"}}")]
    [InlineData("{\"colors\":{\"accent500\":5}}")]
    [InlineData("{\"colors\":{},\"radii\":{\"md\":\"round\"}}")]
    [InlineData("{\"colors\":{},\"radii\":\"8px\"}")]
    [InlineData("{\"colors\":{},\"misc\":{\"skeletonShimmer\":\"soft\"}}")]
    [InlineData("{\"colors\":{},\"typography\":{\"fontSans\":1}}")]
    public void A_template_with_a_value_clients_cannot_read_is_rejected(string tokens)
    {
        Write(DataFolder, "snow", tokens: tokens);

        Loader().Get("snow").Should().BeNull();
    }

    [Theory]
    [InlineData("{\"colors\":{\"accent500\":\"#f00\",\"bgOverlay\":\"rgba(0, 0, 0, 0.7)\",\"infoSoft\":\"rgb(1,2,3)\"}}")]
    [InlineData("{\"colors\":{},\"radii\":{\"sm\":\"0\",\"md\":\"8px\",\"lg\":\"0.5rem\"}}")]
    public void A_template_that_sets_only_some_values_is_accepted(string tokens)
    {
        Write(DataFolder, "snow", tokens: tokens);

        Loader().Get("snow").Should().NotBeNull();
    }

    [Fact]
    public void A_template_can_only_extend_a_built_in_one()
    {
        Write(DataFolder, "snow", extra: "\"extends\":\"vora-aurora\",");
        Write(DataFolder, "ice", extra: "\"extends\":\"snow\",");

        Loader().GetBundles().Select(b => b.Id).Should().Equal("snow");
    }

    [Fact]
    public void The_revision_changes_with_the_manifest_and_its_pictures()
    {
        var bundle = Write(DataFolder, "snow");
        var loader = Loader();
        var first = loader.Get("snow")!.Revision;

        loader.Refresh();
        loader.Get("snow")!.Revision.Should().Be(first);

        Write(DataFolder, "snow", name: "Deeper snow");
        loader.Refresh();
        var edited = loader.Get("snow")!.Revision;
        edited.Should().NotBe(first);

        Directory.CreateDirectory(Path.Combine(bundle, "assets"));
        File.WriteAllText(Path.Combine(bundle, "assets", "snow.jpg"), "picture");
        loader.Refresh();
        loader.Get("snow")!.Revision.Should().NotBe(edited);
    }
}
