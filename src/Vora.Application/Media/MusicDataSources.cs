using Vora.Application.Settings;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.LastFm;
using Vora.Plugins.Providers.ListenBrainz;
using Vora.Plugins.Providers.MusicBrainz;

namespace Vora.Application.Media;

public interface IMusicDataSources
{
    Task<IReadOnlyList<IArtistPopularityProvider>> PopularityAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<ISimilarArtistProvider>> SimilarityAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<IArtistInfoProvider>> ArtistInfoAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<IScrobblingProvider>> ScrobblersAsync(CancellationToken cancellationToken);
    Task<T?> FindAsync<T>(string pluginId, CancellationToken cancellationToken) where T : class, IListeningDataProvider;
}

public class MusicDataSources : IMusicDataSources
{
    private const string EnabledSettingKey = "is_enabled";
    private const string DisabledValue = "false";

    private static readonly string[] Preference =
    {
        ListenBrainzListeningDataProvider.PluginId,
        MusicBrainzMetadataProvider.PluginId,
        LastFmListeningDataProvider.PluginId,
    };

    private readonly IReadOnlyList<IListeningDataProvider> _listening;
    private readonly IReadOnlyList<IArtistInfoProvider> _artistInfo;
    private readonly ISystemSettingsRepository _settings;

    public MusicDataSources(IEnumerable<IListeningDataProvider> listening, IEnumerable<IArtistInfoProvider> artistInfo, ISystemSettingsRepository settings)
    {
        _listening = Ordered(listening);
        _artistInfo = Ordered(artistInfo);
        _settings = settings;
    }

    public Task<IReadOnlyList<IArtistPopularityProvider>> PopularityAsync(CancellationToken cancellationToken) =>
        UsableAsync(_listening.OfType<IArtistPopularityProvider>(), cancellationToken);

    public Task<IReadOnlyList<ISimilarArtistProvider>> SimilarityAsync(CancellationToken cancellationToken) =>
        UsableAsync(_listening.OfType<ISimilarArtistProvider>(), cancellationToken);

    public Task<IReadOnlyList<IScrobblingProvider>> ScrobblersAsync(CancellationToken cancellationToken) =>
        UsableAsync(_listening.OfType<IScrobblingProvider>(), cancellationToken);

    public async Task<IReadOnlyList<IArtistInfoProvider>> ArtistInfoAsync(CancellationToken cancellationToken)
    {
        var usable = new List<IArtistInfoProvider>();
        foreach (var provider in _artistInfo)
        {
            if (await IsEnabledAsync(provider)) usable.Add(provider);
        }
        return usable;
    }

    public async Task<T?> FindAsync<T>(string pluginId, CancellationToken cancellationToken) where T : class, IListeningDataProvider
    {
        var provider = _listening.OfType<T>().FirstOrDefault(p => p.Id == pluginId);
        if (provider == null) return null;
        return await IsEnabledAsync(provider) && await provider.IsConfiguredAsync(cancellationToken) ? provider : null;
    }

    private async Task<IReadOnlyList<T>> UsableAsync<T>(IEnumerable<T> providers, CancellationToken cancellationToken) where T : IListeningDataProvider
    {
        var usable = new List<T>();
        foreach (var provider in providers)
        {
            if (await IsEnabledAsync(provider) && await provider.IsConfiguredAsync(cancellationToken)) usable.Add(provider);
        }
        return usable;
    }

    private async Task<bool> IsEnabledAsync(IVoraPlugin plugin) =>
        await _settings.GetPluginSettingAsync(plugin.Id, EnabledSettingKey) != DisabledValue;

    private static IReadOnlyList<T> Ordered<T>(IEnumerable<T> plugins) where T : IVoraPlugin =>
        plugins
            .Select((plugin, index) => (plugin, index))
            .OrderBy(p => Array.IndexOf(Preference, p.plugin.Id) is var rank && rank >= 0 ? rank : Preference.Length)
            .ThenBy(p => p.index)
            .Select(p => p.plugin)
            .ToList();
}
