using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Analysis;
using Vora.Application.Settings;
using Vora.Application.Templates;
using Vora.Application.Themes;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Tests.Themes;

public sealed class ThemeEditorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-themes-" + Guid.NewGuid().ToString("N"));
    private readonly ServerSetting _saved = new();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly ThemeBundleLoader _bundles;
    private readonly ThemeManager _manager;
    private readonly ThemeEditor _editor;

    private string DataFolder => Path.Combine(_root, "data");
    private string AppFolder => Path.Combine(_root, "app");

    public ThemeEditorTests()
    {
        Place(AppFolder, "shipped");
        _bundles = new ThemeBundleLoader([DataFolder, AppFolder], NullLogger<ThemeBundleLoader>.Instance);
        var registry = new ThemeRegistry(_bundles);
        _settings.GetSettingsForUpdateAsync().Returns(_saved);
        _settings.GetSettingsAsync().Returns(_saved);
        _manager = new ThemeManager(registry, _settings, _notifier);
        _editor = new ThemeEditor(DataFolder, _bundles, registry, _settings, _notifier);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static void Place(string root, string id, string extra = "")
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, id));
        File.WriteAllText(Path.Combine(folder.FullName, "manifest.json"), $$$"""{"id":"{{{id}}}","name":"{{{id}}}","version":"1.0.0","tokens":{"colors":{}}{{{extra}}}}""");
    }

    private static JsonObject Manifest(string name = "Night Shift", string extra = "") =>
        JsonNode.Parse($$$"""{"name":"{{{name}}}","extends":"vora-ocean","tokens":{"colors":{"accent500":"#ff0000"}}{{{extra}}}}""")!.AsObject();

    private static byte[] Picture()
    {
        using var image = new Image<Rgba32>(40, 20, new Rgba32(10, 20, 30));
        using var buffer = new MemoryStream();
        image.SaveAsPng(buffer);
        return buffer.ToArray();
    }

    [Fact]
    public async Task A_new_theme_holds_every_value_of_the_one_it_started_from()
    {
        var created = await _editor.CreateAsync(Manifest());

        created.CanEdit.Should().BeTrue();
        created.Theme.Id.Should().Be("night-shift");
        var manifest = created.Manifest!;
        manifest.ContainsKey("extends").Should().BeFalse();
        manifest["tokens"]!["colors"]!["accent500"]!.GetValue<string>().Should().Be("#ff0000");
        manifest["tokens"]!["colors"]!["bgCanvas"]!.GetValue<string>().Should().Be("#0a1623");
        manifest["tokens"]!["layout"]!["sidebarWidth"]!.GetValue<string>().Should().Be("240px");
        manifest["style"]!["tabs"]!["style"]!.GetValue<string>().Should().Be("underline");
    }

    [Fact]
    public async Task The_list_holds_the_three_built_in_themes_the_apps_own_and_the_custom_ones()
    {
        await _editor.CreateAsync(Manifest());

        var all = await _editor.GetAllAsync();

        all.Select(theme => theme.Theme.Id).Should().Equal("vora-dark", "vora-light", "vora-ocean", "night-shift", "shipped");
        all.Where(theme => theme.CanEdit).Should().ContainSingle().Which.Theme.Id.Should().Be("night-shift");
        all.Take(3).Should().OnlyContain(theme => theme.Manifest == null && theme.Theme.IsBuiltIn);
    }

    [Theory]
    [InlineData("""{"extends":"vora-cinema","tokens":{"colors":{}}}""", "'extends' must name a built-in theme")]
    [InlineData("""{"tokens":{"colors":{"accent500":"red;}"}}}""", "'tokens.colors.accent500'")]
    [InlineData("""{"tokens":{"colors":{}},"style":{"page":{"size":"huge"}}}""", "'style.page.size' must be one of compact, normal, large")]
    [InlineData("""{"tokens":{"colors":{}},"style":{"sidebar":{"fill":7}}}""", "'style.sidebar.fill'")]
    [InlineData("""{"tokens":{"colors":{}},"backgrounds":{"canvas":{"image":"../../secrets.png"}}}""", "a file in the theme's assets folder")]
    public async Task A_theme_with_a_wrong_value_is_refused(string json, string reason)
    {
        var manifest = JsonNode.Parse(json)!.AsObject();
        manifest["name"] = "Broken";

        await _editor.Awaiting(editor => editor.CreateAsync(manifest)).Should().ThrowAsync<TemplateEditException>().WithMessage($"*{reason}*");
        Directory.Exists(DataFolder).Should().BeFalse();
    }

    [Fact]
    public void A_check_warns_about_text_that_is_hard_to_read()
    {
        var check = _editor.Check(Manifest(extra: ""","style":{"sidebar":{"fill":"#111111","text":"#222222"}},"version":"1.0.0" """));

        check.Problem.Should().BeNull();
        check.Warnings.Should().Contain("The menu's text would be hard to read");
    }

    [Fact]
    public async Task Saving_tells_open_admin_pages_and_an_old_copy_cannot_overwrite_it()
    {
        var first = await _editor.CreateAsync(Manifest());
        await _manager.SetActiveIdAsync(first.Theme.Id);
        _notifier.ClearReceivedCalls();

        var second = await _editor.UpdateAsync(first.Theme.Id, Manifest("Late Shift"), first.Theme.Revision);

        await _notifier.Received(1).NotifyAdminThemeChangedAsync("night-shift");
        (await _manager.GetActiveAsync()).Should().Be(new ActiveThemeVM("night-shift", second!.Theme.Revision));
        second.Theme.Revision.Should().NotBe(first.Theme.Revision);
        await _editor.Awaiting(editor => editor.UpdateAsync(first.Theme.Id, Manifest("Lost"), first.Theme.Revision))
            .Should().ThrowAsync<TemplateChangedException>().WithMessage("*this theme*");
    }

    [Fact]
    public async Task Deleting_the_theme_in_use_goes_back_to_Vora_Dark()
    {
        var created = await _editor.CreateAsync(Manifest());
        await _manager.SetActiveIdAsync(created.Theme.Id);
        _notifier.ClearReceivedCalls();

        (await _editor.DeleteAsync(created.Theme.Id)).Should().BeTrue();

        _saved.AdminThemeId.Should().Be("vora-dark");
        await _notifier.Received(1).NotifyAdminThemeChangedAsync("vora-dark");
        Directory.Exists(Path.Combine(DataFolder, created.Theme.Id)).Should().BeFalse();
    }

    [Theory]
    [InlineData("vora-light")]
    [InlineData("shipped")]
    [InlineData("missing")]
    public async Task A_theme_that_is_not_the_admins_own_cannot_be_changed_or_deleted(string id)
    {
        (await _editor.UpdateAsync(id, Manifest(), null)).Should().BeNull();
        (await _editor.DeleteAsync(id)).Should().BeFalse();
        (await _editor.AddPictureAsync(id, Picture())).Should().BeNull();
        Directory.Exists(Path.Combine(AppFolder, "shipped")).Should().BeTrue();
    }

    [Fact]
    public async Task An_export_imports_as_a_second_theme_with_its_picture()
    {
        var id = (await _editor.CreateAsync(Manifest())).Theme.Id;
        var picture = await _editor.AddPictureAsync(id, Picture());
        await _editor.UpdateAsync(id, Manifest(extra: ",\"backgrounds\":{\"pageHeader\":{\"image\":\"" + picture + "\"}}"), null);

        var zip = _editor.Export(id)!;
        var imported = await _editor.ImportAsync(new MemoryStream(zip));

        imported.Theme.Id.Should().Be("night-shift-2");
        new ThemeAssetService(_bundles).ResolveAssetPath("night-shift-2", picture!).Should().NotBeNull();
        new ThemeAssetService(_bundles).ResolveAssetPath("night-shift-2", "../manifest.json").Should().BeNull();
    }

    [Fact]
    public async Task A_zip_of_something_else_is_refused()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = zip.CreateEntry("notes.txt").Open();
            entry.Write(Encoding.UTF8.GetBytes("hello"));
        }

        buffer.Position = 0;
        await _editor.Awaiting(editor => editor.ImportAsync(buffer)).Should().ThrowAsync<TemplateEditException>().WithMessage("*doesn't hold a Vora theme*");
    }

    [Theory]
    [InlineData("active")]
    [InlineData("check")]
    [InlineData("import")]
    [InlineData("vora-dark")]
    public async Task A_name_never_takes_an_address_or_a_built_in_id(string name) =>
        (await _editor.CreateAsync(Manifest(name))).Theme.Id.Should().Be($"{name}-2");

    [Fact]
    public async Task A_theme_put_in_the_folder_by_hand_is_found_when_the_page_opens()
    {
        Place(DataFolder, "by-hand");

        (await _editor.GetAllAsync()).Should().Contain(theme => theme.Theme.Id == "by-hand" && theme.CanEdit);
    }
}
