using System.Text.Json.Nodes;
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

    [Fact]
    public void Apps_get_a_new_picture_address_when_the_file_is_replaced()
    {
        var bundle = Write(DataFolder, "snow",
            extra: "\"backgrounds\":{\"canvas\":{\"image\":\"snow.jpg\"},\"titlePage\":{\"image\":\"https://example.test/a.jpg\"},\"loginCanvas\":{\"image\":\"missing.jpg\"}},");
        var picture = Path.Combine(bundle, "assets", "snow.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(picture)!);
        File.WriteAllText(picture, "picture");
        var loader = Loader();
        var registry = new ClientTemplateRegistry(loader);
        string ImageOf(string slot) => JsonNode.Parse(registry.GetManifestJson("snow")!)!["backgrounds"]![slot]!["image"]!.GetValue<string>();

        var first = ImageOf("canvas");
        first.Should().MatchRegex("^v-[0-9a-f]{12}/snow\\.jpg$");
        ImageOf("titlePage").Should().Be("https://example.test/a.jpg");
        ImageOf("loginCanvas").Should().Be("missing.jpg");
        loader.Get("snow")!.ManifestJson.Should().Contain("\"snow.jpg\"");
        new ClientTemplateAssetService(loader).ResolveAssetPath("snow", first).Should().Be(Path.GetFullPath(picture));

        File.WriteAllText(picture, "another picture");
        loader.Refresh();
        ImageOf("canvas").Should().NotBe(first);
    }

    private string? StyleOf(string style)
    {
        Write(DataFolder, "snow", extra: $"\"style\":{style},");
        var json = Loader().Get("snow")?.ManifestJson;
        return json == null ? null : JsonNode.Parse(json)!["style"]!.ToJsonString();
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{\"buttons\":{\"shape\":\"round\"}}")]
    [InlineData("{\"buttons\":{\"radius\":\"8px\"}}")]
    [InlineData("{\"tabs\":{\"fill\":\"tomato\"}}")]
    [InlineData("{\"cards\":{\"showTitles\":\"yes\"}}")]
    [InlineData("{\"rows\":{\"posterSize\":\"huge\"}}")]
    [InlineData("{\"grids\":{\"devices\":{\"tv\":6}}}")]
    [InlineData("{\"cast\":{\"pictureSize\":\"huge\"}}")]
    [InlineData("{\"extras\":{\"devices\":{\"tv\":{\"pictureSize\":2}}}}")]
    [InlineData("{\"navigation\":null}")]
    [InlineData("{\"surfaces\":{\"look\":\"clear\"}}")]
    [InlineData("{\"banner\":{\"message\":5}}")]
    [InlineData("{\"banner\":{\"message\":\"One\\nTwo\"}}")]
    [InlineData("{\"banner\":{\"message\":\"A greeting that goes on for far too long to fit\"}}")]
    [InlineData("{\"logo\":{\"picture\":\"hat.png\"}}")]
    public void A_style_setting_clients_cannot_read_is_rejected(string style)
    {
        StyleOf(style).Should().BeNull();
    }

    [Theory]
    [InlineData("solid")]
    [InlineData("frosted")]
    [InlineData("tinted")]
    public void A_glass_look_is_sent_as_written(string look)
    {
        var style = $"{{\"surfaces\":{{\"look\":\"{look}\"}}}}";
        StyleOf(style).Should().Be(style);
    }

    [Fact]
    public void A_greeting_and_a_logo_picture_are_sent_as_written()
    {
        const string style = "{\"banner\":{\"message\":\"Happy New Year\",\"fill\":\"#112233\"},\"logo\":{\"picture\":\"fireworks\",\"color\":\"#ffd166\"}}";
        StyleOf(style).Should().Be(style);
    }

    [Fact]
    public void A_style_in_range_is_sent_as_written()
    {
        const string style = "{\"buttons\":{\"shape\":\"pill\",\"fill\":\"#112233\"},\"tabs\":{\"style\":\"underline\"},"
            + "\"cards\":{\"radius\":0,\"showTitles\":false},\"rows\":{\"posterSize\":\"large\",\"devices\":{\"phone\":{\"posterSize\":\"small\"}}},"
            + "\"grids\":{\"devices\":{\"tv\":{\"columns\":6}}},"
            + "\"cast\":{\"pictureSize\":\"large\"},\"extras\":{\"pictureSize\":\"small\",\"devices\":{\"tv\":{\"pictureSize\":\"medium\"}}},"
            + "\"navigation\":{\"placement\":\"floating\",\"size\":\"icons\",\"radius\":20,\"autoHide\":true,\"autoCollapse\":false}}";

        StyleOf(style).Should().Be(style);
    }

    [Theory]
    [InlineData("{\"buttons\":{\"radius\":900}}", "{\"buttons\":{\"radius\":40}}")]
    [InlineData("{\"cards\":{\"radius\":-4}}", "{\"cards\":{\"radius\":0}}")]
    [InlineData("{\"rows\":{\"spacing\":0}}", "{\"rows\":{\"spacing\":4}}")]
    [InlineData("{\"grids\":{\"devices\":{\"phone\":{\"columns\":12},\"web\":{\"columns\":5.6}}}}", "{\"grids\":{\"devices\":{\"phone\":{\"columns\":5},\"web\":{\"columns\":6}}}}")]
    public void A_number_outside_its_range_is_brought_back_in(string style, string expected)
    {
        StyleOf(style).Should().Be(expected);
    }

    [Theory]
    [InlineData("{\"colors\":{\"textPrimary\":\"#222222\",\"bgCanvas\":\"#000000\"}}", 1)]
    [InlineData("{\"colors\":{\"textPrimary\":\"rgba(255, 255, 255, 0.1)\",\"bgCanvas\":\"#000\"}}", 1)]
    [InlineData("{\"colors\":{\"textPrimary\":\"#ffffff\",\"bgCanvas\":\"#000000\"}}", 0)]
    [InlineData("{\"colors\":{\"textPrimary\":\"#222222\"}}", 0)]
    [InlineData("{\"colors\":{\"accentContrast\":\"#ffffff\",\"accent500\":\"rgba(255, 255, 255, 0.2)\"}}", 0)]
    public void Text_that_is_hard_to_read_is_a_warning_and_not_a_rejection(string tokens, int warnings)
    {
        Write(DataFolder, "snow", tokens: tokens);

        Loader().Get("snow")!.Warnings.Should().HaveCount(warnings);
    }

    [Theory]
    [InlineData("null", true)]
    [InlineData("{\"canvas\":null}", true)]
    [InlineData("{\"canvas\":{\"image\":\"assets/snow.webp\",\"tint\":\"rgba(0, 0, 0, 0.5)\"}}", true)]
    [InlineData("{\"titlePage\":{\"image\":\"https://example.test/snow.jpg\"}}", true)]
    [InlineData("{\"canvas\":\"snow.webp\"}", false)]
    [InlineData("{\"canvas\":{\"tint\":\"#000000\"}}", false)]
    [InlineData("{\"canvas\":{\"image\":\"http://example.test/snow.jpg\"}}", false)]
    [InlineData("{\"canvas\":{\"image\":\"../other/snow.webp\"}}", false)]
    [InlineData("{\"canvas\":{\"image\":\"snow.webp\",\"tint\":\"navy\"}}", false)]
    public void A_background_needs_a_picture_every_client_can_load(string backgrounds, bool accepted)
    {
        Write(DataFolder, "snow", extra: $"\"backgrounds\":{backgrounds},");

        (Loader().Get("snow") != null).Should().Be(accepted);
    }
}
