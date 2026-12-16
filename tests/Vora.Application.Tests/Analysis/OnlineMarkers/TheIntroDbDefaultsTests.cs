using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Ai;
using Vora.Application.FileSystem;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.TheIntroDb;

namespace Vora.Application.Tests.Analysis.OnlineMarkers;

public class TheIntroDbDefaultsTests
{
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly Dictionary<string, string> _saved = new();
    private readonly TheIntroDbMarkerProvider _provider;

    public TheIntroDbDefaultsTests()
    {
        _settings.GetAllPluginSettingsAsync(TheIntroDbMarkerProvider.PluginId).Returns(_ => new Dictionary<string, string>(_saved));
        _settings.GetPluginSettingAsync(TheIntroDbMarkerProvider.PluginId, Arg.Any<string>())
            .Returns(call => _saved.TryGetValue(call.ArgAt<string>(1), out var value) ? value : null);

        var pluginSettings = Substitute.For<IPluginSettingsProvider>();
        pluginSettings.GetSettingAsync(TheIntroDbMarkerProvider.PluginId, Arg.Any<string>())
            .Returns(call => _saved.TryGetValue(call.ArgAt<string>(1), out var value) ? value : null);
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IPluginSettingsProvider)).Returns(pluginSettings);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(services);
        var scopes = Substitute.For<IServiceScopeFactory>();
        scopes.CreateScope().Returns(scope);

        _provider = new TheIntroDbMarkerProvider(Substitute.For<IHttpClientFactory>(), scopes, NullLogger<TheIntroDbMarkerProvider>.Instance);
    }

    private PluginManager Plugins()
    {
        var openAi = Substitute.For<IOpenAiClient>();
        return new PluginManager([_provider], _settings, Options.Create(new StoragePathsOptions()), openAi, NullLogger<PluginManager>.Instance);
    }

    [Fact]
    public async Task A_fresh_server_has_TheIntroDB_on_with_no_key_and_sharing_off()
    {
        var manager = new SystemSettingsManager(_settings, [_provider], Substitute.For<IServiceProvider>());

        var fields = (await manager.GetPluginSettingsAsync(TheIntroDbMarkerProvider.PluginId)).ToDictionary(f => f.Key, f => f.Value);

        fields[PluginSwitch.SettingKey].Should().Be("true");
        fields[TheIntroDbMarkerProvider.ApiKeySetting].Should().BeNullOrEmpty();
        fields[TheIntroDbMarkerProvider.AllowSharingSetting].Should().Be("false");
        (await _settings.IsPluginOnAsync(TheIntroDbMarkerProvider.PluginId)).Should().BeTrue();
        (await _provider.IsSharingAsync(TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    [Fact]
    public async Task A_fresh_server_lists_TheIntroDB_as_on_and_ready_without_a_key()
    {
        var listed = (await Plugins().GetActivePluginsAsync()).Single();
        var options = await Plugins().GetPluginOptionsAsync(_provider.Type, "Movie");

        listed.IsEnabled.Should().BeTrue();
        listed.RequiresConfiguration.Should().BeFalse();
        options.Select(o => o.Id).Should().Equal(TheIntroDbMarkerProvider.PluginId);
    }

    [Fact]
    public async Task A_server_where_an_admin_switched_TheIntroDB_off_keeps_it_off()
    {
        _saved[PluginSwitch.SettingKey] = PluginSwitch.OffValue;

        (await _settings.IsPluginOnAsync(TheIntroDbMarkerProvider.PluginId)).Should().BeFalse();
        (await Plugins().GetActivePluginsAsync()).Single().IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task A_key_alone_does_not_start_sharing()
    {
        _saved[TheIntroDbMarkerProvider.ApiKeySetting] = "key";

        (await _provider.IsSharingAsync(TestContext.Current.CancellationToken)).Should().BeFalse();
    }
}
