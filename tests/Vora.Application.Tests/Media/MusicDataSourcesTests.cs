using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.LastFm;
using Vora.Plugins.Providers.ListenBrainz;
using Vora.Plugins.Providers.MusicBrainz;

namespace Vora.Application.Tests.Media;

public class MusicDataSourcesTests
{
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IPluginSettingsProvider _pluginSettings = Substitute.For<IPluginSettingsProvider>();

    private MusicDataSources Sources()
    {
        var factory = Substitute.For<IHttpClientFactory>();
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IPluginSettingsProvider)).Returns(_pluginSettings);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(services);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);

        var lastFm = new LastFmListeningDataProvider(factory, scopeFactory, new LastFmProGate(), NullLogger<LastFmListeningDataProvider>.Instance);
        var listenBrainz = new ListenBrainzListeningDataProvider(factory, scopeFactory, NullLogger<ListenBrainzListeningDataProvider>.Instance);
        var musicBrainz = new MusicBrainzMetadataProvider(factory, scopeFactory, NullLogger<MusicBrainzMetadataProvider>.Instance);

        return new MusicDataSources(new IListeningDataProvider[] { lastFm, listenBrainz }, new IArtistInfoProvider[] { musicBrainz }, _settings);
    }

    private void LastFmKey(string? key) =>
        _pluginSettings.GetSettingAsync(LastFmListeningDataProvider.PluginId, "api_key").Returns(key);

    [Fact]
    public async Task A_new_server_uses_listenbrainz_and_musicbrainz_with_no_configuration()
    {
        LastFmKey(null);
        var sources = Sources();
        var ct = TestContext.Current.CancellationToken;

        (await sources.PopularityAsync(ct)).Select(p => p.Id).Should().Equal(ListenBrainzListeningDataProvider.PluginId);
        (await sources.SimilarityAsync(ct)).Select(p => p.Id).Should().Equal(ListenBrainzListeningDataProvider.PluginId);
        (await sources.ScrobblersAsync(ct)).Select(p => p.Id).Should().Equal(ListenBrainzListeningDataProvider.PluginId);
        (await sources.ArtistInfoAsync(ct)).Select(p => p.Id).Should().Equal(MusicBrainzMetadataProvider.PluginId);
    }

    [Fact]
    public async Task A_server_with_a_last_fm_key_keeps_last_fm_behind_listenbrainz()
    {
        LastFmKey("existing-key");
        var sources = Sources();
        var ct = TestContext.Current.CancellationToken;

        (await sources.PopularityAsync(ct)).Select(p => p.Id).Should().Equal(ListenBrainzListeningDataProvider.PluginId, LastFmListeningDataProvider.PluginId);
        (await sources.ScrobblersAsync(ct)).Select(p => p.Id).Should().Equal(ListenBrainzListeningDataProvider.PluginId, LastFmListeningDataProvider.PluginId);
        (await sources.FindAsync<IWebAuthScrobblingProvider>(LastFmListeningDataProvider.PluginId, ct)).Should().NotBeNull();
    }

    [Fact]
    public async Task A_plugin_switched_off_is_never_used()
    {
        LastFmKey("existing-key");
        _settings.GetPluginSettingAsync(ListenBrainzListeningDataProvider.PluginId, "is_enabled").Returns("false");
        _settings.GetPluginSettingAsync(MusicBrainzMetadataProvider.PluginId, "is_enabled").Returns("false");
        var sources = Sources();
        var ct = TestContext.Current.CancellationToken;

        (await sources.PopularityAsync(ct)).Select(p => p.Id).Should().Equal(LastFmListeningDataProvider.PluginId);
        (await sources.ArtistInfoAsync(ct)).Should().BeEmpty();
        (await sources.FindAsync<IUserTokenScrobblingProvider>(ListenBrainzListeningDataProvider.PluginId, ct)).Should().BeNull();
    }

    [Fact]
    public async Task Last_fm_without_a_key_cannot_be_found_for_sign_in()
    {
        LastFmKey(null);

        (await Sources().FindAsync<IWebAuthScrobblingProvider>(LastFmListeningDataProvider.PluginId, TestContext.Current.CancellationToken)).Should().BeNull();
    }
}
