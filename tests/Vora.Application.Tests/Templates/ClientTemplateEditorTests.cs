using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Analysis;
using Vora.Application.Settings;
using Vora.Application.Templates;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Tests.Templates;

public sealed class ClientTemplateEditorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-editor-" + Guid.NewGuid().ToString("N"));
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly ClientTemplateBundleLoader _bundles;
    private readonly TemplateSharingStore _sharing;
    private readonly ClientTemplateEditor _editor;

    private string DataFolder => Path.Combine(_root, "data");
    private string AppFolder => Path.Combine(_root, "app");

    public ClientTemplateEditorTests()
    {
        var bundle = Directory.CreateDirectory(Path.Combine(AppFolder, "shipped"));
        File.WriteAllText(Path.Combine(bundle.FullName, "manifest.json"), """{"id":"shipped","name":"Shipped","version":"1.0.0","tokens":{"colors":{}}}""");
        _bundles = new ClientTemplateBundleLoader([DataFolder, AppFolder], NullLogger<ClientTemplateBundleLoader>.Instance);
        _sharing = NewSharingStore();
        _settings.GetSettingsForUpdateAsync().Returns(new ServerSetting());
        _settings.GetSettingsAsync().Returns(new ServerSetting());
        _editor = new ClientTemplateEditor(DataFolder, _bundles, new ClientTemplateRegistry(_bundles), _sharing, _settings, _notifier);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private TemplateSharingStore NewSharingStore() => new(DataFolder, NullLogger<TemplateSharingStore>.Instance);

    private static JsonObject Manifest(string name = "Snow Day", string extra = "") =>
        JsonNode.Parse($$$"""{"name":"{{{name}}}","extends":"vora-noir","tokens":{"colors":{"accent500":"#ff0000"}}{{{extra}}}}""")!.AsObject();

    private static byte[] Picture(int width = 40, int height = 20, bool seeThrough = false, bool withPlace = false)
    {
        using var image = new Image<Rgba32>(width, height, seeThrough ? new Rgba32(10, 20, 30, 100) : new Rgba32(10, 20, 30));
        if (withPlace)
        {
            image.Metadata.ExifProfile = new ExifProfile();
            image.Metadata.ExifProfile.SetValue(ExifTag.GPSLatitudeRef, "N");
        }

        using var buffer = new MemoryStream();
        image.SaveAsPng(buffer);
        return buffer.ToArray();
    }

    private static MemoryStream Zip(params (string Name, byte[] Content)[] files)
    {
        var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        }

        buffer.Position = 0;
        return buffer;
    }

    private static byte[] Text(string value) => Encoding.UTF8.GetBytes(value);

    [Fact]
    public async Task A_new_template_gets_a_free_id_and_is_shared_with_nobody()
    {
        var first = await _editor.CreateAsync(Manifest());
        var second = await _editor.CreateAsync(Manifest());

        first.Template.Id.Should().Be("snow-day");
        second.Template.Id.Should().Be("snow-day-2");
        first.CanEdit.Should().BeTrue();
        first.Sharing.Should().BeEquivalentTo(TemplateSharing.WithNobody);
        await _notifier.Received(2).NotifyClientTemplateConfigurationChangedAsync();
    }

    [Fact]
    public async Task A_new_template_holds_its_own_copy_of_everything_in_the_built_in_one()
    {
        var manifest = Manifest();
        manifest["extends"] = "vora-velvet";
        var made = await _editor.CreateAsync(manifest);

        made.Manifest!.ContainsKey("extends").Should().BeFalse();
        Value(made, "tokens.colors.accent500").Should().Be("#ff0000");
        Value(made, "tokens.colors.bgCanvas").Should().Be("#1a0a0e");
        Value(made, "tokens.radii.xl").Should().Be("22px");
        Value(made, "backgrounds.loginCanvas.image").Should().Be("picture-vora-velvet.jpg");
        File.Exists(Path.Combine(DataFolder, made.Template.Id, "assets", "picture-vora-velvet.jpg")).Should().BeTrue();
    }

    [Fact]
    public async Task A_template_saved_with_a_link_keeps_it_until_it_is_saved_again_and_leaves_complete()
    {
        var folder = Directory.CreateDirectory(Path.Combine(DataFolder, "old")).FullName;
        var linked = """{"id":"old","name":"Old","version":"1.0.0","extends":"vora-aurora","tokens":{"colors":{}},"backgrounds":{"canvas":null}}""";
        File.WriteAllText(Path.Combine(folder, "manifest.json"), linked);
        var opened = (await _editor.GetAllAsync()).Single(t => t.Template.Id == "old");

        var imported = await _editor.ImportAsync(new MemoryStream(_editor.Export("old")!));
        File.ReadAllText(Path.Combine(folder, "manifest.json")).Should().Be(linked);
        var saved = await _editor.UpdateAsync("old", opened.Manifest!, opened.Template.Revision);

        foreach (var template in new[] { imported, saved! })
        {
            template.Manifest!.ContainsKey("extends").Should().BeFalse();
            template.Manifest!["backgrounds"]!["canvas"].Should().BeNull();
            Value(template, "tokens.colors.bgCanvas").Should().Be("#020617");
            File.Exists(Path.Combine(DataFolder, template.Template.Id, "assets", "picture-vora-aurora.jpg")).Should().BeTrue();
        }
    }

    [Fact]
    public async Task A_template_without_a_link_gets_the_fallback_tokens_and_no_pictures()
    {
        var made = await _editor.CreateAsync(JsonNode.Parse("""{"name":"Plain","tokens":{"colors":{}}}""")!.AsObject());

        Value(made, "tokens.colors.accent500").Should().NotBeEmpty();
        made.Manifest!.ContainsKey("backgrounds").Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(BuiltIns))]
    public async Task A_copy_of_a_built_in_passes_the_checks_without_warnings(string id)
    {
        var manifest = JsonNode.Parse("""{"name":"Copy","tokens":{"colors":{}}}""")!.AsObject();
        manifest["extends"] = id;
        var made = await _editor.CreateAsync(manifest);

        made.Warnings.Should().BeEmpty();
    }

    public static TheoryData<string> BuiltIns => [.. BuiltInTemplates.Ids];

    private static string Value(AdminTemplateVM template, string path) =>
        path.Split('.').Aggregate((JsonNode)template.Manifest!, (at, name) => at[name]!).GetValue<string>();

    [Theory]
    [InlineData("Vora Noir", "vora-noir-2")]
    [InlineData("../../etc", "etc")]
    [InlineData("\u2744", "template")]
    public async Task An_id_is_always_a_safe_folder_name(string name, string id)
    {
        (await _editor.CreateAsync(Manifest(name))).Template.Id.Should().Be(id);
    }

    [Fact]
    public async Task A_template_that_clients_could_not_use_is_not_saved()
    {
        await _editor.Awaiting(e => e.CreateAsync(Manifest(extra: ",\"style\":{\"buttons\":{\"fill\":\"tomato\"}}"))).Should().ThrowAsync<TemplateEditException>();
        await _editor.Awaiting(e => e.CreateAsync(Manifest(name: " "))).Should().ThrowAsync<TemplateEditException>();

        (await _editor.GetAllAsync()).Should().OnlyContain(t => t.Template.IsBuiltIn || t.Template.Id == "shipped");
    }

    [Fact]
    public async Task Saving_changes_the_revision_and_an_edit_of_an_old_copy_is_refused()
    {
        var created = await _editor.CreateAsync(Manifest());
        var id = created.Template.Id;

        var saved = await _editor.UpdateAsync(id, Manifest("Snowier"), created.Template.Revision);

        saved!.Template.Name.Should().Be("Snowier");
        saved.Template.Id.Should().Be(id);
        saved.Template.Revision.Should().NotBe(created.Template.Revision);
        await _editor.Awaiting(e => e.UpdateAsync(id, Manifest("Lost"), created.Template.Revision)).Should().ThrowAsync<TemplateChangedException>();
    }

    [Fact]
    public async Task A_template_in_the_app_folder_can_be_copied_but_not_changed()
    {
        _editor.Get("shipped")!.CanEdit.Should().BeFalse();
        (await _editor.UpdateAsync("shipped", Manifest(), null)).Should().BeNull();
        (await _editor.DeleteAsync("shipped")).Should().BeFalse();

        var copy = await _editor.CopyAsync("shipped", "Mine");

        copy!.CanEdit.Should().BeTrue();
        copy.Template.Name.Should().Be("Mine");
    }

    [Fact]
    public async Task Every_holiday_template_is_valid_readable_and_shared_with_everyone()
    {
        foreach (var holiday in _editor.GetHolidays())
        {
            holiday.Added.Should().BeFalse();

            var added = await _editor.AddHolidayAsync(holiday.Id);

            added!.CanEdit.Should().BeTrue();
            added.Warnings.Should().BeEmpty(holiday.Name);
            added.Sharing.Everyone.Should().BeTrue();
            foreach (var slot in added.Manifest!["backgrounds"]!.AsObject())
            {
                File.Exists(Path.Combine(DataFolder, holiday.Id, "assets", slot.Value!["image"]!.GetValue<string>())).Should().BeTrue();
            }
        }

        _editor.GetHolidays().Should().HaveCount(8).And.OnlyContain(holiday => holiday.Added);
    }

    [Fact]
    public async Task Adding_a_holiday_again_keeps_the_changes_made_to_it()
    {
        await _editor.AddHolidayAsync("christmas");
        await _editor.SetSharingAsync("christmas", TemplateSharing.WithNobody);
        await _editor.UpdateAsync("christmas", Manifest(), null);

        var again = await _editor.AddHolidayAsync("christmas");

        again!.Template.Name.Should().Be("Snow Day");
        again.Sharing.Everyone.Should().BeFalse();
        (await _editor.AddHolidayAsync("arbor-day")).Should().BeNull();
    }

    [Fact]
    public async Task A_template_never_takes_an_id_the_api_uses_itself()
    {
        var manifest = Manifest();
        manifest["name"] = "Default";

        (await _editor.CreateAsync(manifest)).Template.Id.Should().Be("default-2");
    }

    [Fact]
    public async Task Adding_a_picture_does_not_make_the_open_template_look_changed()
    {
        var created = await _editor.CreateAsync(Manifest());
        await _editor.AddPictureAsync(created.Template.Id, Picture());

        await _editor.Awaiting(e => e.UpdateAsync(created.Template.Id, Manifest(), created.Template.Revision)).Should().NotThrowAsync();
    }

    [Fact]
    public async Task An_uploaded_picture_is_made_safe_and_removed_once_nothing_uses_it()
    {
        var id = (await _editor.CreateAsync(Manifest())).Template.Id;
        var used = await _editor.AddPictureAsync(id, Picture(4000, 1000, withPlace: true));
        var clear = await _editor.AddPictureAsync(id, Picture(seeThrough: true));
        var assets = Path.Combine(DataFolder, id, "assets");

        used.Should().EndWith(".jpg");
        clear.Should().EndWith(".png");
        var info = Image.Identify(Path.Combine(assets, used!));
        info.Width.Should().Be(2560);
        info.Metadata.ExifProfile.Should().BeNull();

        await _editor.UpdateAsync(id, Manifest(extra: $",\"backgrounds\":{{\"canvas\":{{\"image\":\"{used}\"}}}}"), null);

        Directory.GetFiles(assets).Select(Path.GetFileName).Should().Equal(used);
        await _editor.Awaiting(e => e.AddPictureAsync(id, Text("<svg onload='x'/>"))).Should().ThrowAsync<TemplateEditException>();
    }

    [Fact]
    public async Task An_exported_template_imports_as_a_new_one()
    {
        var id = (await _editor.CreateAsync(Manifest())).Template.Id;
        var picture = await _editor.AddPictureAsync(id, Picture());
        await _editor.UpdateAsync(id, Manifest(extra: $",\"backgrounds\":{{\"canvas\":{{\"image\":\"{picture}\"}}}}"), null);
        await _editor.SetSharingAsync(id, TemplateSharing.WithEveryone);

        var imported = await _editor.ImportAsync(new MemoryStream(_editor.Export(id)!));

        imported.Template.Id.Should().Be("snow-day-2");
        imported.Sharing.Should().BeEquivalentTo(TemplateSharing.WithNobody);
        File.Exists(Path.Combine(DataFolder, "snow-day-2", "assets", picture!)).Should().BeTrue();
    }

    [Fact]
    public async Task A_zipped_template_folder_imports_too()
    {
        var zip = Zip(("winter/manifest.json", Text(Manifest().ToJsonString())), ("winter/assets/snow.png", Picture()), ("winter/readme.txt", Text("hi")));

        var imported = await _editor.ImportAsync(zip);

        Directory.GetFiles(Path.Combine(DataFolder, imported.Template.Id), "*", SearchOption.AllDirectories).Should().HaveCount(2);
    }

    [Theory]
    [InlineData("assets/../../evil.png")]
    [InlineData("assets/.hidden.png")]
    [InlineData("assets/page.html")]
    [InlineData("assets/snow.jpg")]
    public async Task An_import_holds_only_pictures_with_safe_names(string name)
    {
        var zip = Zip(("manifest.json", Text(Manifest().ToJsonString())), (name, Picture()));

        await _editor.Awaiting(e => e.ImportAsync(zip)).Should().ThrowAsync<TemplateEditException>();

        Directory.Exists(Path.Combine(DataFolder, "snow-day")).Should().BeFalse();
        File.Exists(Path.Combine(_root, "evil.png")).Should().BeFalse();
    }

    [Fact]
    public async Task An_import_that_is_not_a_template_is_refused()
    {
        foreach (var file in new[] { new MemoryStream(Text("not a zip")), Zip(("readme.txt", Text("hi"))), Zip(("manifest.json", Text("[1]"))), Zip(("manifest.json", Text("{"))) })
        {
            await _editor.Awaiting(e => e.ImportAsync(file)).Should().ThrowAsync<TemplateEditException>();
        }
    }

    [Fact]
    public async Task Sharing_is_kept_and_a_template_put_there_by_hand_is_for_everyone()
    {
        var id = (await _editor.CreateAsync(Manifest())).Template.Id;
        var account = Guid.NewGuid();
        await _editor.SetSharingAsync(id, new TemplateSharing { AccountIds = [account, account] });

        var reopened = NewSharingStore();

        reopened.Get(id).AccountIds.Should().Equal(account);
        reopened.Get(id).Everyone.Should().BeFalse();
        reopened.Get("shipped").Everyone.Should().BeTrue();
    }

    [Fact]
    public void A_damaged_sharing_file_shares_nothing()
    {
        Directory.CreateDirectory(DataFolder);
        File.WriteAllText(Path.Combine(DataFolder, "sharing.json"), "{");

        NewSharingStore().Get("snow").Should().BeEquivalentTo(TemplateSharing.WithNobody);
    }

    [Theory]
    [InlineData("vora-noir", "Vora Noir", 1)]
    [InlineData("vora-velvet", "Vora Velvet", 2)]
    public async Task A_retired_template_becomes_an_ordinary_one_for_everyone(string id, string name, int files)
    {
        await _editor.KeepRetiredAsync(id);

        var kept = _editor.Get(id)!;
        kept.CanEdit.Should().BeTrue();
        kept.Template.IsBuiltIn.Should().BeFalse();
        kept.Template.Name.Should().Be(name);
        kept.Sharing.Everyone.Should().BeTrue();
        _editor.ReadOwnTemplates()[id].Should().HaveCount(files);
    }

    [Fact]
    public async Task A_retired_template_keeps_the_admins_changes_and_stays_deleted()
    {
        await _editor.KeepRetiredAsync("vora-noir");
        var manifest = _editor.Get("vora-noir")!.Manifest!;
        manifest["name"] = "Mine";
        await _editor.UpdateAsync("vora-noir", manifest, null);

        await _editor.KeepRetiredAsync("vora-noir");
        _editor.Get("vora-noir")!.Template.Name.Should().Be("Mine");

        await _editor.DeleteAsync("vora-noir");
        await _editor.KeepRetiredAsync("vora-noir");
        _editor.Get("vora-noir").Should().BeNull();
    }

    [Fact]
    public async Task Only_a_retired_template_can_be_kept()
    {
        await _editor.KeepRetiredAsync("vora-cinema");

        _editor.ReadOwnTemplates().Should().BeEmpty();
    }

    [Fact]
    public void A_template_on_disk_that_starts_from_a_retired_one_is_sent_complete()
    {
        var folder = Directory.CreateDirectory(Path.Combine(DataFolder, "old")).FullName;
        File.WriteAllText(Path.Combine(folder, "manifest.json"), """{"id":"old","name":"Old","version":"1.0.0","extends":"vora-velvet","tokens":{"colors":{"accent500":"#ff0000"}}}""");
        _bundles.Refresh();

        var sent = JsonNode.Parse(_bundles.Get("old")!.ClientManifestJson)!;
        sent["extends"].Should().BeNull();
        sent["tokens"]!["colors"]!["accent500"]!.GetValue<string>().Should().Be("#ff0000");
        sent["tokens"]!["colors"]!["bgCanvas"].Should().NotBeNull();
        File.Exists(Path.Combine(folder, "assets", "picture-vora-velvet.jpg")).Should().BeTrue();
    }

    [Fact]
    public async Task The_default_template_stays_shared_with_everyone()
    {
        var id = (await _editor.CreateAsync(Manifest())).Template.Id;
        await _editor.SetSharingAsync(id, TemplateSharing.WithEveryone);
        _settings.GetSettingsAsync().Returns(new ServerSetting { DefaultClientTemplateId = id });

        await _editor.Awaiting(e => e.SetSharingAsync(id, new TemplateSharing { AccountIds = [Guid.NewGuid()] })).Should().ThrowAsync<TemplateEditException>();
        _sharing.Get(id).Everyone.Should().BeTrue();

        _settings.GetSettingsAsync().Returns(new ServerSetting { DefaultClientTemplateId = "vora-noir" });
        (await _editor.SetSharingAsync(id, TemplateSharing.WithNobody))!.Sharing.Everyone.Should().BeFalse();
    }

    [Fact]
    public async Task Opening_the_list_finds_a_template_copied_into_the_folder_and_tells_the_clients_once()
    {
        var folder = Path.Combine(DataFolder, "by-hand");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "manifest.json"), """{"id":"by-hand","name":"By hand","version":"1.0.0","tokens":{"colors":{}}}""");

        (await _editor.GetAllAsync()).Select(item => item.Template.Id).Should().Contain("by-hand");
        await _editor.GetAllAsync();
        await _notifier.Received(1).NotifyClientTemplateConfigurationChangedAsync();

        Directory.Delete(folder, recursive: true);
        (await _editor.GetAllAsync()).Select(item => item.Template.Id).Should().NotContain("by-hand");
        await _notifier.Received(2).NotifyClientTemplateConfigurationChangedAsync();
    }

    [Fact]
    public async Task Deleting_the_default_template_puts_the_default_back()
    {
        var settings = new ServerSetting { DefaultClientTemplateId = "snow-day" };
        _settings.GetSettingsForUpdateAsync().Returns(settings);
        await _editor.CreateAsync(Manifest());

        (await _editor.DeleteAsync("snow-day")).Should().BeTrue();

        settings.DefaultClientTemplateId.Should().Be("vora-cinema");
        _editor.Get("snow-day").Should().BeNull();
        _sharing.Get("snow-day").Everyone.Should().BeTrue();
    }

    [Fact]
    public async Task A_restore_brings_back_the_files_and_the_sharing()
    {
        var id = (await _editor.CreateAsync(Manifest())).Template.Id;
        await _editor.AddPictureAsync(id, Picture());
        var saved = _editor.ReadOwnTemplates();
        await _editor.DeleteAsync(id);

        await _editor.RestoreAsync(saved, new Dictionary<string, TemplateSharing> { [id] = TemplateSharing.WithEveryone });

        saved.Keys.Should().Equal(id);
        _editor.Get(id)!.Sharing.Everyone.Should().BeTrue();
        Directory.GetFiles(Path.Combine(DataFolder, id, "assets")).Should().ContainSingle();
    }
}
