using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Ai;
using Vora.Application.FileSystem;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Plugins;

public class PluginManagerTests
{
    private readonly ISystemSettingsRepository _settings;
    private readonly IOptions<StoragePathsOptions> _storage;
    private readonly IOpenAiClient _openAi;

    public PluginManagerTests()
    {
        _settings = Substitute.For<ISystemSettingsRepository>();
        _storage = Options.Create(new StoragePathsOptions());
        _openAi = Substitute.For<IOpenAiClient>();
        _openAi.IsConfiguredAsync().Returns(true);
    }

    private PluginManager Build(params IVoraPlugin[] plugins) =>
        new(plugins, _settings, _storage, _openAi, NullLogger<PluginManager>.Instance);

    private static IVoraPlugin MakePlugin(string id, string type = "Metadata", bool isSystem = false, bool isAi = false,
        List<PluginSettingDefinitionDto>? definitions = null)
    {
        var plugin = Substitute.For<IVoraPlugin>();
        plugin.Id.Returns(id);
        plugin.Name.Returns($"{id}-name");
        plugin.Version.Returns("1.0.0");
        plugin.Description.Returns("desc");
        plugin.Type.Returns(type);
        plugin.IsSystemPlugin.Returns(isSystem);
        plugin.IsAiPlugin.Returns(isAi);
        plugin.GetSettingDefinitions().Returns(definitions ?? new List<PluginSettingDefinitionDto>());
        return plugin;
    }

    private sealed class TestablePlugin(PluginConnectionTestResult result) : IVoraPlugin, IPluginConnectionTest
    {
        public string Id => "testable";
        public string Name => "Testable";
        public string Version => "1.0";
        public string Description => "d";
        public bool IsSystemPlugin => false;
        public string Type => "Metadata";
        public int Tested { get; private set; }
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => new List<PluginSettingDefinitionDto>();

        public Task<PluginConnectionTestResult> TestConnectionAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken = default)
        {
            Tested++;
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task GetActivePluginsAsync_supports_connection_test_true_only_for_testable_plugin()
    {
        var testable = (await Build(new TestablePlugin(PluginConnectionTestResult.Ok("ok"))).GetActivePluginsAsync()).ToList();
        testable[0].SupportsConnectionTest.Should().BeTrue();

        var plain = (await Build(MakePlugin("p1")).GetActivePluginsAsync()).ToList();
        plain[0].SupportsConnectionTest.Should().BeFalse();
    }

    [Fact]
    public async Task TestPluginConnectionAsync_returns_fail_for_unknown_plugin()
    {
        var result = await Build().TestPluginConnectionAsync("nope", new Dictionary<string, string>());

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("not found");
    }

    [Fact]
    public async Task TestPluginConnectionAsync_returns_fail_when_plugin_does_not_support_testing()
    {
        var result = await Build(MakePlugin("p1")).TestPluginConnectionAsync("p1", new Dictionary<string, string>());

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("does not support");
    }

    [Fact]
    public async Task TestPluginConnectionAsync_returns_the_plugins_result_for_a_testable_plugin()
    {
        var result = await Build(new TestablePlugin(PluginConnectionTestResult.Ok("great")))
            .TestPluginConnectionAsync("testable", new Dictionary<string, string>());

        result.Success.Should().BeTrue();
        result.Message.Should().Be("great");
    }

    [Fact]
    public async Task A_switched_off_plugin_is_not_tested()
    {
        var plugin = new TestablePlugin(PluginConnectionTestResult.Ok("great"));
        _settings.GetPluginSettingAsync("testable", "is_enabled").Returns("false");

        var result = await Build(plugin).TestPluginConnectionAsync("testable", new Dictionary<string, string> { ["api_key"] = "key" });

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("switched off");
        plugin.Tested.Should().Be(0);
    }

    [Fact]
    public async Task GetActivePluginsAsync_returns_plugin_with_enabled_true_when_setting_absent()
    {
        var plugin = MakePlugin("p1");
        _settings.GetPluginSettingAsync("p1", "is_enabled").Returns((string?)null);

        var result = (await Build(plugin).GetActivePluginsAsync()).ToList();

        result.Should().ContainSingle();
        result[0].Id.Should().Be("p1");
        result[0].IsEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task GetActivePluginsAsync_returns_enabled_false_when_setting_is_literal_false()
    {
        var plugin = MakePlugin("p1");
        _settings.GetPluginSettingAsync("p1", "is_enabled").Returns("false");

        var result = (await Build(plugin).GetActivePluginsAsync()).ToList();

        result[0].IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task GetActivePluginsAsync_returns_enabled_true_for_any_non_false_value()
    {
        var plugin = MakePlugin("p1");
        _settings.GetPluginSettingAsync("p1", "is_enabled").Returns("true");

        var result = (await Build(plugin).GetActivePluginsAsync()).ToList();

        result[0].IsEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task GetActivePluginsAsync_maps_all_plugin_metadata()
    {
        var plugin = MakePlugin("p1", type: "Metadata", isSystem: true, isAi: true);
        plugin.DeveloperName.Returns("Acme");
        plugin.DocumentationUrl.Returns("https://docs.example.com");
        plugin.LatestVersionApiUrl.Returns("https://api.example.com/version");

        var result = (await Build(plugin).GetActivePluginsAsync()).ToList();

        result[0].Name.Should().Be("p1-name");
        result[0].Version.Should().Be("1.0.0");
        result[0].Type.Should().Be("Metadata");
        result[0].IsSystemPlugin.Should().BeTrue();
        result[0].IsAiPlugin.Should().BeTrue();
        result[0].DeveloperName.Should().Be("Acme");
        result[0].DocumentationUrl.Should().Be("https://docs.example.com");
        result[0].LatestVersionApiUrl.Should().Be("https://api.example.com/version");
    }

    private sealed class HintPlugin : IVoraPlugin
    {
        public string Id => "hint";
        public string Name => "Hint";
        public string Version => "1.0";
        public string Description => "d";
        public bool IsSystemPlugin => false;
        public string Type => "Metadata";
        public string? ExternalConfigurationHint => "Configure under System Settings → Request Servers.";
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => new List<PluginSettingDefinitionDto>();
    }

    [Fact]
    public async Task GetActivePluginsAsync_maps_external_configuration_hint()
    {
        var result = (await Build(new HintPlugin()).GetActivePluginsAsync()).ToList();

        result[0].ExternalConfigurationHint.Should().Be("Configure under System Settings → Request Servers.");
    }

    [Fact]
    public async Task GetActivePluginsAsync_has_settings_is_false_when_plugin_has_no_definitions()
    {
        var plugin = MakePlugin("p1");

        var result = (await Build(plugin).GetActivePluginsAsync()).ToList();

        result[0].HasSettings.Should().BeFalse();
        result[0].RequiresConfiguration.Should().BeFalse();
    }

    [Fact]
    public async Task GetActivePluginsAsync_requires_configuration_when_a_no_default_field_is_blank()
    {
        var plugin = MakePlugin("p1", definitions: new List<PluginSettingDefinitionDto>
        {
            new() { Key = "api_key", Required = true }
        });
        _settings.GetAllPluginSettingsAsync("p1").Returns(new Dictionary<string, string>());

        var result = (await Build(plugin).GetActivePluginsAsync()).ToList();

        result[0].HasSettings.Should().BeTrue();
        result[0].RequiresConfiguration.Should().BeTrue();
    }

    [Fact]
    public async Task GetActivePluginsAsync_does_not_require_configuration_when_required_field_is_filled()
    {
        var plugin = MakePlugin("p1", definitions: new List<PluginSettingDefinitionDto>
        {
            new() { Key = "api_key", Required = true }
        });
        _settings.GetAllPluginSettingsAsync("p1").Returns(new Dictionary<string, string> { ["api_key"] = "abc123" });

        var result = (await Build(plugin).GetActivePluginsAsync()).ToList();

        result[0].RequiresConfiguration.Should().BeFalse();
    }

    [Fact]
    public async Task GetActivePluginsAsync_does_not_require_configuration_for_blank_field_that_has_a_default()
    {
        var plugin = MakePlugin("p1", definitions: new List<PluginSettingDefinitionDto>
        {
            new() { Key = "region", Required = true, DefaultValue = "US" }
        });
        _settings.GetAllPluginSettingsAsync("p1").Returns(new Dictionary<string, string>());

        var result = (await Build(plugin).GetActivePluginsAsync()).ToList();

        result[0].RequiresConfiguration.Should().BeFalse();
    }

    [Fact]
    public async Task GetPluginOptionsAsync_filters_by_type_case_insensitively()
    {
        var a = MakePlugin("a", type: "Metadata");
        var b = MakePlugin("b", type: "metadata");
        var c = MakePlugin("c", type: "Artwork");

        var result = (await Build(a, b, c).GetPluginOptionsAsync("Metadata")).ToList();

        result.Select(o => o.Id).Should().BeEquivalentTo(new[] { "a", "b" });
    }

    [Fact]
    public async Task GetPluginOptionsAsync_orders_by_id()
    {
        var z = MakePlugin("z", type: "Metadata");
        var a = MakePlugin("a", type: "Metadata");
        var m = MakePlugin("m", type: "Metadata");

        var result = (await Build(z, a, m).GetPluginOptionsAsync("Metadata")).ToList();

        result.Select(o => o.Id).Should().Equal("a", "m", "z");
    }

    [Fact]
    public async Task GetPluginOptionsAsync_excludes_disabled_plugins()
    {
        var enabled = MakePlugin("on", type: "Metadata");
        var disabled = MakePlugin("off", type: "Metadata");
        _settings.GetPluginSettingAsync("off", "is_enabled").Returns("false");

        var result = (await Build(enabled, disabled).GetPluginOptionsAsync("Metadata")).ToList();

        result.Select(o => o.Id).Should().Equal("on");
    }

    [Fact]
    public async Task GetPluginOptionsAsync_excludes_plugin_with_missing_required_setting()
    {
        var plugin = MakePlugin("p1", type: "Metadata", definitions: new List<PluginSettingDefinitionDto>
        {
            new() { Key = "api_key", Required = true }
        });
        _settings.GetAllPluginSettingsAsync("p1").Returns(new Dictionary<string, string>());

        var result = (await Build(plugin).GetPluginOptionsAsync("Metadata")).ToList();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPluginOptionsAsync_excludes_plugin_with_whitespace_required_setting()
    {
        var plugin = MakePlugin("p1", type: "Metadata", definitions: new List<PluginSettingDefinitionDto>
        {
            new() { Key = "api_key", Required = true }
        });
        _settings.GetAllPluginSettingsAsync("p1").Returns(new Dictionary<string, string> { ["api_key"] = "   " });

        var result = (await Build(plugin).GetPluginOptionsAsync("Metadata")).ToList();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPluginOptionsAsync_offers_a_plugin_that_borrows_another_plugins_key_only_once_that_key_is_saved()
    {
        var owner = MakePlugin("mdblist_collection_sync", type: "Collection_Sync", definitions: new List<PluginSettingDefinitionDto>
        {
            new() { Key = "api_key", Required = true }
        });
        var borrower = MakePlugin("mdblist_rotten_tomatoes", type: "Ratings");
        borrower.SettingsFromPluginId.Returns("mdblist_collection_sync");
        _settings.GetAllPluginSettingsAsync("mdblist_collection_sync").Returns(new Dictionary<string, string>());

        (await Build(owner, borrower).GetPluginOptionsAsync("Ratings")).Should().BeEmpty();

        _settings.GetAllPluginSettingsAsync("mdblist_collection_sync").Returns(new Dictionary<string, string> { ["api_key"] = "key" });

        (await Build(owner, borrower).GetPluginOptionsAsync("Ratings")).Select(o => o.Id).Should().Equal("mdblist_rotten_tomatoes");
    }

    [Fact]
    public async Task GetPluginOptionsAsync_includes_plugin_with_no_required_settings()
    {
        var plugin = MakePlugin("p1", type: "Metadata", definitions: new List<PluginSettingDefinitionDto>());

        var result = (await Build(plugin).GetPluginOptionsAsync("Metadata")).ToList();

        result.Should().ContainSingle();
        result[0].ExternalIdLabel.Should().Be("ID");
        result[0].ExternalIdPlaceholder.Should().Be("Enter ID");
    }

    [Fact]
    public async Task GetPluginOptionsAsync_excludes_ai_plugin_when_openai_key_not_configured()
    {
        _openAi.IsConfiguredAsync().Returns(false);
        var plugin = MakePlugin("ai", type: "Metadata", isSystem: true, isAi: true);

        var result = (await Build(plugin).GetPluginOptionsAsync("Metadata")).ToList();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPluginOptionsAsync_includes_ai_plugin_when_openai_key_configured()
    {
        _openAi.IsConfiguredAsync().Returns(true);
        var plugin = MakePlugin("ai", type: "Metadata", isSystem: true, isAi: true);

        var result = (await Build(plugin).GetPluginOptionsAsync("Metadata")).ToList();

        result.Should().ContainSingle();
        result[0].Id.Should().Be("ai");
    }

    [Fact]
    public async Task GetPluginOptionsAsync_uses_chronology_provider_label_when_plugin_is_chronology_provider()
    {
        var plugin = Substitute.For<IChronologyProvider>();
        plugin.Id.Returns("chrono");
        plugin.Name.Returns("ChronoProvider");
        plugin.Type.Returns("Chronology");
        plugin.Version.Returns("1.0");
        plugin.Description.Returns("d");
        plugin.GetSettingDefinitions().Returns(new List<PluginSettingDefinitionDto>());
        plugin.ExternalIdLabel.Returns("TMDB Collection ID");
        plugin.ExternalIdPlaceholder.Returns("e.g. 10");

        var result = (await Build(plugin).GetPluginOptionsAsync("Chronology")).ToList();

        result.Should().ContainSingle();
        result[0].ExternalIdLabel.Should().Be("TMDB Collection ID");
        result[0].ExternalIdPlaceholder.Should().Be("e.g. 10");
    }

    [Fact]
    public async Task UploadPluginAsync_rejects_non_dll_files()
    {
        var manager = Build();
        await using var stream = new MemoryStream();
        var file = new UploadedFile(stream, "evil.exe");

        var act = async () => await manager.UploadPluginAsync(file);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*.dll*");
    }

    [Fact]
    public async Task UploadPluginAsync_writes_dll_to_configured_plugins_path()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "vora-plugin-test-" + Guid.NewGuid());
        try
        {
            var options = Options.Create(new StoragePathsOptions { Plugins = tempDir });
            var manager = new PluginManager(Array.Empty<IVoraPlugin>(), _settings, options, _openAi, NullLogger<PluginManager>.Instance);

            var content = new byte[] { 1, 2, 3, 4 };
            await using var stream = new MemoryStream(content);
            var file = new UploadedFile(stream, "my-plugin.dll");

            await manager.UploadPluginAsync(file);

            var expectedPath = Path.Combine(tempDir, "my-plugin.dll");
            File.Exists(expectedPath).Should().BeTrue();
            File.ReadAllBytes(expectedPath).Should().Equal(content);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("../evil.dll", "evil.dll")]
    [InlineData(@"..\evil.dll", "evil.dll")]
    [InlineData(@"..\..\..\evil.dll", "evil.dll")]
    [InlineData("/etc/evil.dll", "evil.dll")]
    [InlineData(@"C:\Windows\System32\evil.dll", "evil.dll")]
    [InlineData(@"C:\fakepath\Vora.Plugin.Example.dll", "Vora.Plugin.Example.dll")]
    [InlineData("My Plugin: Été?.dll", "My Plugin\uFF1A Été\uFF1F.dll")]
    [InlineData("plugin..dll", "plugin\u2024.dll")]
    [InlineData("CON.dll", "CON_.dll")]
    [InlineData("Plugin.DLL", "Plugin.DLL")]
    [InlineData("AUX.Plugin.dll", "AUX․Plugin.dll")]
    public async Task UploadPluginAsync_keeps_the_upload_inside_the_plugins_folder_under_a_safe_name(string clientName, string stored)
    {
        var root = Path.Combine(Path.GetTempPath(), "vora-plugin-test-" + Guid.NewGuid());
        var plugins = Path.Combine(root, "plugins");
        try
        {
            var manager = new PluginManager(Array.Empty<IVoraPlugin>(), _settings, Options.Create(new StoragePathsOptions { Plugins = plugins }), _openAi, NullLogger<PluginManager>.Instance);
            await using var stream = new MemoryStream([1, 2, 3]);

            await manager.UploadPluginAsync(new UploadedFile(stream, clientName));

            Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(Path.GetFileName)
                .Should().Equal(stored);
            File.ReadAllBytes(Path.Combine(plugins, stored)).Should().Equal(1, 2, 3);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task UploadPluginAsync_keeps_dll_on_a_name_too_long_to_store_whole()
    {
        var plugins = Path.Combine(Path.GetTempPath(), "vora-plugin-test-" + Guid.NewGuid());
        try
        {
            var manager = new PluginManager(Array.Empty<IVoraPlugin>(), _settings, Options.Create(new StoragePathsOptions { Plugins = plugins }), _openAi, NullLogger<PluginManager>.Instance);
            await using var stream = new MemoryStream([1]);

            await manager.UploadPluginAsync(new UploadedFile(stream, new string('p', 300) + ".dll"));

            var stored = Path.GetFileName(Directory.EnumerateFiles(plugins).Should().ContainSingle().Subject);
            stored.Should().Be(new string('p', 193) + "\u2026.dll");
            System.Text.Encoding.UTF8.GetByteCount(stored).Should().BeLessThanOrEqualTo(SafeFileName.DefaultMaxUtf8Bytes);
        }
        finally
        {
            if (Directory.Exists(plugins)) Directory.Delete(plugins, recursive: true);
        }
    }

    [Theory]
    [InlineData("evil.dll/")]
    [InlineData("evil.dll.exe")]
    [InlineData("evil.dll ")]
    [InlineData("dll")]
    [InlineData("")]
    public async Task UploadPluginAsync_refuses_a_name_that_does_not_end_in_dll(string clientName)
    {
        await using var stream = new MemoryStream();

        var act = async () => await Build().UploadPluginAsync(new UploadedFile(stream, clientName));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*.dll*");
    }

    [Fact]
    public void UninstallPlugin_returns_false_for_unknown_id()
    {
        var manager = Build(MakePlugin("known"));

        manager.UninstallPlugin("unknown").Should().BeFalse();
    }

    [Fact]
    public void UninstallPlugin_throws_for_system_plugin()
    {
        var systemPlugin = MakePlugin("sys", isSystem: true);
        var manager = Build(systemPlugin);

        var act = () => manager.UninstallPlugin("sys");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*system*");
    }

    // ---------- Optional settings must not count as missing configuration ----------
    //
    // A plugin is unconfigured when something it declared Required is blank.
    // An optional setting left empty is the ordinary state of most plugins —
    // treating it as missing marked them "Setup needed" permanently AND hid
    // them from the metadata/artwork pickers, which is how adding a TVDB
    // subscriber PIN removed TVDB from the provider list entirely.

    private static PluginSettingDefinitionDto Setting(string key, bool required, string? defaultValue = null) => new()
    {
        Key = key,
        Label = key,
        Type = "text",
        Required = required,
        DefaultValue = defaultValue ?? string.Empty
    };

    private void SavedSettings(string pluginId, Dictionary<string, string> values) =>
        _settings.GetAllPluginSettingsAsync(pluginId).Returns(values);

    private static List<PluginSettingDefinitionDto> KeyAndOptionalPin() =>
        new() { Setting("api_key", required: true), Setting("subscriber_pin", required: false) };

    [Fact]
    public async Task A_filled_required_setting_leaves_an_empty_optional_one_configured()
    {
        var plugin = MakePlugin("tvdb_metadata", definitions: KeyAndOptionalPin());
        SavedSettings("tvdb_metadata", new Dictionary<string, string> { ["api_key"] = "key-123" });

        var vm = (await Build(plugin).GetActivePluginsAsync()).Single();

        vm.RequiresConfiguration.Should().BeFalse();
    }

    [Fact]
    public async Task A_plugin_with_its_required_setting_filled_is_offered_as_a_provider()
    {
        var plugin = MakePlugin("tvdb_metadata", definitions: KeyAndOptionalPin());
        SavedSettings("tvdb_metadata", new Dictionary<string, string> { ["api_key"] = "key-123" });

        var options = (await Build(plugin).GetPluginOptionsAsync("Metadata")).ToList();

        options.Should().ContainSingle().Which.Id.Should().Be("tvdb_metadata");
    }

    [Fact]
    public async Task A_missing_required_setting_still_means_setup_is_needed()
    {
        var plugin = MakePlugin("tvdb_metadata", definitions: KeyAndOptionalPin());
        SavedSettings("tvdb_metadata", new Dictionary<string, string> { ["subscriber_pin"] = "ABCD" });

        var vm = (await Build(plugin).GetActivePluginsAsync()).Single();

        vm.RequiresConfiguration.Should().BeTrue();
    }

    [Fact]
    public async Task A_plugin_missing_its_required_setting_is_not_offered_as_a_provider()
    {
        var plugin = MakePlugin("tvdb_metadata", definitions: KeyAndOptionalPin());
        SavedSettings("tvdb_metadata", new Dictionary<string, string>());

        var options = (await Build(plugin).GetPluginOptionsAsync("Metadata")).ToList();

        options.Should().BeEmpty();
    }

    // tmdb_discovery is the real case: two optional settings, no required one.
    // It was permanently "Setup needed" before this, despite needing nothing.
    [Fact]
    public async Task A_plugin_whose_settings_are_all_optional_needs_no_setup()
    {
        var plugin = MakePlugin("tmdb_discovery", definitions: new List<PluginSettingDefinitionDto>
        {
            Setting("discovery_region", required: false),
            Setting("discovery_language", required: false)
        });
        SavedSettings("tmdb_discovery", new Dictionary<string, string>());

        var vm = (await Build(plugin).GetActivePluginsAsync()).Single();

        vm.RequiresConfiguration.Should().BeFalse();
        (await Build(plugin).GetPluginOptionsAsync("Metadata")).Should().ContainSingle();
    }

    // A required setting shipping a default is already answered.
    [Fact]
    public async Task A_required_setting_with_a_default_counts_as_configured()
    {
        var plugin = MakePlugin("p", definitions: new List<PluginSettingDefinitionDto>
        {
            Setting("mode", required: true, defaultValue: "auto")
        });
        SavedSettings("p", new Dictionary<string, string>());

        var vm = (await Build(plugin).GetActivePluginsAsync()).Single();

        vm.RequiresConfiguration.Should().BeFalse();
    }

    [Fact]
    public async Task A_required_setting_saved_as_whitespace_is_not_configured()
    {
        var plugin = MakePlugin("p", definitions: new List<PluginSettingDefinitionDto> { Setting("api_key", required: true) });
        SavedSettings("p", new Dictionary<string, string> { ["api_key"] = "   " });

        var vm = (await Build(plugin).GetActivePluginsAsync()).Single();

        vm.RequiresConfiguration.Should().BeTrue();
    }
}
