using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Plugins.Providers.ListenBrainz;

namespace Vora.Application.Tests.Media;

// ListenBrainz needs no key for an artist's totals, but its top songs and albums
// answer only to a user token. An admin running Vora from Docker or Unraid sets
// that token as Vora__PluginSettings__listenbrainz_listening__read_token, so this
// drives the seeder against the REAL provider: a renamed setting key would make
// the documented variable silently do nothing.
public class ListenBrainzEnvSeedingTests
{
    private const string Prefix = "Vora:PluginSettings:listenbrainz_listening:";

    private readonly ISystemSettingsRepository _settingsRepo = Substitute.For<ISystemSettingsRepository>();

    private static ListenBrainzListeningDataProvider RealProvider() => new(
        Substitute.For<IHttpClientFactory>(),
        new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
        NullLogger<ListenBrainzListeningDataProvider>.Instance);

    private async Task<List<(string Plugin, string Key, string Value)>> SeedAsync(Dictionary<string, string?> env)
    {
        var written = new List<(string, string, string)>();
        _settingsRepo.When(r => r.SetPluginSettingAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()))
            .Do(call => written.Add((call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<string>(2))));

        var config = new ConfigurationBuilder().AddInMemoryCollection(env).Build();
        var seeder = new PluginSettingsEnvSeeder(config, [RealProvider()], _settingsRepo, NullLogger<PluginSettingsEnvSeeder>.Instance);

        await seeder.SeedAsync(TestContext.Current.CancellationToken);
        return written;
    }

    [Fact]
    public async Task The_documented_read_token_variable_is_written_to_the_setting_the_plugin_reads()
    {
        var written = await SeedAsync(new Dictionary<string, string?> { [Prefix + "read_token"] = "lb-token" });

        written.Should().ContainSingle().Which.Should().Be(
            (ListenBrainzListeningDataProvider.PluginId, ListenBrainzListeningDataProvider.ReadTokenSettingKey, "lb-token"));
    }

    [Fact]
    public async Task Every_setting_the_plugin_declares_can_be_seeded_from_the_environment()
    {
        var declared = RealProvider().GetSettingDefinitions().Select(d => d.Key).ToList();
        var env = declared.ToDictionary(key => Prefix + key, key => (string?)$"value-for-{key}");

        var written = await SeedAsync(env);

        written.Select(w => w.Key).Should().BeEquivalentTo(declared);
    }

    [Fact]
    public async Task A_token_already_saved_in_the_admin_is_not_replaced()
    {
        _settingsRepo.GetPluginSettingAsync(ListenBrainzListeningDataProvider.PluginId, ListenBrainzListeningDataProvider.ReadTokenSettingKey)
            .Returns("saved-in-admin");

        var written = await SeedAsync(new Dictionary<string, string?> { [Prefix + "read_token"] = "lb-token" });

        written.Should().BeEmpty();
    }
}
