using Microsoft.Extensions.Logging;
using Vora.Application.Discovery.Requests;
using Vora.Application.Discovery.ViewModels;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Plugins.Dtos;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Enums;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Discovery;

public interface IDiscoveryManager
{
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetReadingSectionsAsync();
    Task<List<DiscoveryRowConfig>> GetAdminRowConfigsAsync(CancellationToken cancellationToken = default, bool showReading = false);
    Task UpdateAdminRowConfigsAsync(List<DiscoveryRowConfigRequest> configs);
    Task<IEnumerable<DiscoveryItemVM>> GetRowItemsAsync(string providerId, string rowId, int page = 1, CancellationToken cancellationToken = default, MediaViewer? viewer = null, DiscoveryReader? reader = null);
    Task<DiscoveryItemDetailsVM?> GetItemDetailsAsync(string providerId, string externalId, string type, CancellationToken cancellationToken = default, MediaViewer? viewer = null, DiscoveryReader? reader = null);
    Task<DiscoveryActorVM?> GetActorDetailsAsync(string providerId, string externalId, CancellationToken cancellationToken = default, MediaViewer? viewer = null, DiscoveryReader? reader = null);
    Task<IEnumerable<DiscoveryItemVM>> SearchAsync(string query, CancellationToken cancellationToken = default, MediaViewer? viewer = null);
    Task<IEnumerable<DiscoveryItemVM>> SearchReadingAsync(string section, string query, MediaViewer viewer, CancellationToken cancellationToken = default);
    Task<IEnumerable<TheaterDto>> GetShowtimesAsync(string movieTitle, string location, DateTime date, int? maxTheaters);
    Task<bool> IsTheaterAutoLoadEnabledAsync();
}

public sealed record DiscoveryReader(Guid? ProfileId);

public class DiscoveryManager(
    IEnumerable<IDiscoveryProvider> plugins,
    IEnumerable<IDiscoveryTheaterProvider> theaterPlugins,
    IDiscoveryRepository repository,
    IMediaRepository mediaRepository,
    IRequestRepository requestRepository,
    IReadingDiscovery reading,
    ILogger<DiscoveryManager> logger) : IDiscoveryManager
{
    // Every row on the Discover page comes from one of these providers, and one
    // without a key returns none at all. No provider configured is therefore an
    // empty page, which is what the nav must not offer.
    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        foreach (var plugin in plugins.Where(IsScreen))
        {
            if (await plugin.IsConfiguredAsync(cancellationToken)) return true;
        }

        return false;
    }

    public Task<IReadOnlyList<string>> GetReadingSectionsAsync() => reading.GetSectionsAsync();

    private static bool IsScreen(IDiscoveryProvider provider) => !provider.Sections.Any(DiscoverySections.IsReading);

    public async Task<List<DiscoveryRowConfig>> GetAdminRowConfigsAsync(CancellationToken cancellationToken = default, bool showReading = false)
    {
        var dbConfigs = await repository.GetRowConfigsAsync();
        var availableRows = new List<DiscoveryRowDefinitionDto>();

        foreach (var plugin in plugins.Where(IsScreen))
        {
            availableRows.AddRange(await plugin.GetAvailableRowsAsync(cancellationToken));
        }

        if (showReading)
        {
            var sections = await reading.GetSectionsAsync();
            availableRows.AddRange(reading.GetRows(sections));
            foreach (var plugin in plugins.Where(plugin => plugin.Sections.Any(sections.Contains)))
            {
                availableRows.AddRange((await plugin.GetAvailableRowsAsync(cancellationToken)).Where(row => sections.Contains(row.Section)));
            }
        }

        var result = new List<DiscoveryRowConfig>();
        var order = 0;

        foreach (var dbRow in dbConfigs)
        {
            var matchingPluginRow = availableRows.FirstOrDefault(r => r.Id == dbRow.RowId && r.ProviderId == dbRow.ProviderId);

            if (matchingPluginRow == null)
            {
                continue;
            }

            dbRow.ProviderName = ProviderNameOf(dbRow.ProviderId);
            dbRow.Section = matchingPluginRow.Section;
            result.Add(dbRow);
            availableRows.Remove(matchingPluginRow);
            order = Math.Max(order, dbRow.OrderIndex) + 1;
        }

        foreach (var newRow in availableRows)
        {
            result.Add(new DiscoveryRowConfig
            {
                Id = Guid.NewGuid(),
                RowId = newRow.Id,
                ProviderId = newRow.ProviderId,
                Name = newRow.Name,
                ProviderName = ProviderNameOf(newRow.ProviderId),
                Section = newRow.Section,
                OrderIndex = order++,
                IsEnabled = newRow.IsOnByDefault
            });
        }

        return result.OrderBy(r => r.OrderIndex).ToList();
    }

    private string ProviderNameOf(string providerId)
    {
        if (providerId == reading.ProviderId) return reading.ProviderName;
        var plugin = plugins.FirstOrDefault(p => p.Id == providerId);
        return plugin?.ProviderName ?? plugin?.Name ?? providerId;
    }

    private bool IsReadingProvider(string providerId) =>
        providerId == reading.ProviderId || plugins.Any(plugin => plugin.Id == providerId && !IsScreen(plugin));

    public async Task UpdateAdminRowConfigsAsync(List<DiscoveryRowConfigRequest> configs)
    {
        var entities = new List<DiscoveryRowConfig>(configs.Count);
        for (var i = 0; i < configs.Count; i++)
        {
            var source = configs[i];
            entities.Add(new DiscoveryRowConfig
            {
                Id = Guid.NewGuid(),
                RowId = source.RowId,
                ProviderId = source.ProviderId,
                Name = source.Name,
                OrderIndex = i,
                IsEnabled = source.IsEnabled
            });
        }

        var sent = configs.Select(config => (config.ProviderId, config.RowId)).ToHashSet();
        foreach (var kept in (await repository.GetRowConfigsAsync()).Where(row => IsReadingProvider(row.ProviderId) && !sent.Contains((row.ProviderId, row.RowId))))
        {
            entities.Add(new DiscoveryRowConfig
            {
                Id = Guid.NewGuid(),
                RowId = kept.RowId,
                ProviderId = kept.ProviderId,
                Name = kept.Name,
                OrderIndex = entities.Count,
                IsEnabled = kept.IsEnabled
            });
        }

        try
        {
            await repository.UpdateRowConfigsAsync(entities);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to update discovery row configs.");
            throw;
        }
    }

    public async Task<IEnumerable<DiscoveryItemVM>> GetRowItemsAsync(string providerId, string rowId, int page = 1, CancellationToken cancellationToken = default, MediaViewer? viewer = null, DiscoveryReader? reader = null)
    {
        var dbConfigs = await repository.GetRowConfigsAsync();
        var rowConfig = dbConfigs.FirstOrDefault(c => c.ProviderId == providerId && c.RowId == rowId);
        var isShown = IsReadingProvider(providerId)
            ? reader != null && (rowConfig?.IsEnabled ?? await IsOnByDefaultAsync(providerId, rowId, cancellationToken))
            : rowConfig?.IsEnabled == true;
        if (!isShown)
        {
            logger.LogInformation("Discovery row {ProviderId}/{RowId} requested but is disabled or no longer configured.", providerId, rowId);
            throw new KeyNotFoundException($"Discovery row \"{rowId}\" is not available.");
        }

        if (providerId == reading.ProviderId)
        {
            return page > 1 ? [] : await reading.GetRowItemsAsync(rowId, reader?.ProfileId, viewer ?? MediaViewer.Everyone, cancellationToken);
        }

        var plugin = plugins.FirstOrDefault(p => p.Id == providerId);
        if (plugin == null)
        {
            logger.LogWarning("Discovery provider {ProviderId} not registered. Row {RowId} cannot be loaded.", providerId, rowId);
            throw new InvalidOperationException($"Discovery provider \"{providerId}\" is not installed or enabled.");
        }

        try
        {
            var items = await plugin.GetRowItemsAsync(rowId, page, cancellationToken);
            return await EnrichWithStatusAsync(items, viewer ?? MediaViewer.Everyone);
        }
        catch (HttpRequestException ex) when (!IsScreen(plugin))
        {
            logger.LogInformation("Discovery provider {ProviderId} could not load row {RowId}: {Reason}", providerId, rowId, ex.Message);
            throw;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Discovery provider {ProviderId} failed to load row {RowId} (page {Page}).", providerId, rowId, page);
            throw;
        }
    }

    private async Task<bool> IsOnByDefaultAsync(string providerId, string rowId, CancellationToken cancellationToken)
    {
        var rows = providerId == reading.ProviderId
            ? reading.GetRows(DiscoverySections.Reading)
            : plugins.FirstOrDefault(plugin => plugin.Id == providerId) is { } plugin ? await plugin.GetAvailableRowsAsync(cancellationToken) : [];
        return rows.Any(row => row.Id == rowId && row.IsOnByDefault);
    }

    private async Task<List<DiscoveryItemVM>> EnrichWithStatusAsync(IEnumerable<DiscoveryItemDto> items, MediaViewer viewer)
    {
        var list = items.ToList();
        if (list.Count > 0 && list.All(item => DiscoverySections.IsReading(item.Type)))
        {
            return list.Zip(await reading.FindLocalAsync(list, viewer), DiscoveryItemVM.From).ToList();
        }

        var existing = new HashSet<(string ExternalId, string Type)>();
        var localIdByKey = new Dictionary<(string ExternalId, string Type), Guid>();
        var requestByKey = new Dictionary<(string ExternalId, string Type), MediaRequest>();

        var groups = list
            .Where(i => !string.IsNullOrWhiteSpace(i.ExternalId))
            .GroupBy(i => i.Type);

        foreach (var group in groups)
        {
            var type = group.Key;
            var ids = group.Select(i => i.ExternalId).Distinct().ToList();

            foreach (var pair in await mediaRepository.GetLocalIdsByExternalIdsAsync(ids, type, viewer.Access))
            {
                existing.Add((pair.Key, type));
                localIdByKey[(pair.Key, type)] = pair.Value;
            }

            if (!viewer.CanRequest) continue;
            foreach (var pair in await requestRepository.GetRequestsAsync(ids, type))
            {
                if (pair.Value.Status == RequestStatus.Available && !existing.Contains((pair.Key, type))) continue;
                requestByKey[(pair.Key, type)] = pair.Value;
            }
        }

        var result = new List<DiscoveryItemVM>(list.Count);
        foreach (var item in list)
        {
            var hasId = !string.IsNullOrWhiteSpace(item.ExternalId);
            var key = (item.ExternalId, item.Type);

            result.Add(new DiscoveryItemVM
            {
                ExternalId = item.ExternalId,
                ProviderId = item.ProviderId,
                Title = item.Title,
                Type = item.Type,
                Year = item.Year,
                ReleaseDate = item.ReleaseDate,
                PosterUrl = item.PosterUrl,
                ContentRating = item.ContentRating,
                InLibrary = hasId && existing.Contains(key),
                MediaItemId = hasId && localIdByKey.TryGetValue(key, out var localId) ? localId : null,
                RequestStatus = hasId && requestByKey.TryGetValue(key, out var request) ? request.Status : null
            });
        }
        return result;
    }

    public async Task<DiscoveryItemDetailsVM?> GetItemDetailsAsync(string providerId, string externalId, string type, CancellationToken cancellationToken = default, MediaViewer? viewer = null, DiscoveryReader? reader = null)
    {
        var plugin = plugins.FirstOrDefault(p => p.Id == providerId && (reader != null || IsScreen(p)));
        if (plugin == null)
        {
            return null;
        }

        try
        {
            var details = await plugin.GetItemDetailsAsync(externalId, type, cancellationToken);
            if (details == null)
            {
                return null;
            }

            if (DiscoverySections.IsReading(details.Type))
            {
                return DiscoveryItemDetailsVM.FromDto(details, (await reading.FindLocalAsync([details], viewer ?? MediaViewer.Everyone, cancellationToken))[0]);
            }

            var inLibrary = !string.IsNullOrWhiteSpace(details.ExternalId)
                && (await mediaRepository.GetExistingExternalIdsAsync([details.ExternalId], details.Type, (viewer ?? MediaViewer.Everyone).Access)).Any();

            return DiscoveryItemDetailsVM.FromDto(details, inLibrary);
        }
        catch (HttpRequestException ex) when (!IsScreen(plugin))
        {
            logger.LogInformation("Discovery provider {ProviderId} could not load a title: {Reason}", providerId, ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Discovery provider {ProviderId} failed to load details for {ExternalId} ({Type}).", providerId, externalId, type);
            return null;
        }
    }

    public async Task<DiscoveryActorVM?> GetActorDetailsAsync(string providerId, string externalId, CancellationToken cancellationToken = default, MediaViewer? viewer = null, DiscoveryReader? reader = null)
    {
        var plugin = plugins.FirstOrDefault(p => p.Id == providerId && (reader != null || IsScreen(p)));
        if (plugin == null)
        {
            return null;
        }

        try
        {
            var actor = await plugin.GetActorDetailsAsync(externalId, cancellationToken);
            if (actor == null) return null;

            var deduped = actor.Filmography
                .Where(i => !string.IsNullOrWhiteSpace(i.ExternalId))
                .GroupBy(i => (i.ExternalId, i.Type))
                .Select(g => g.First())
                .ToList();

            return new DiscoveryActorVM
            {
                ExternalId = actor.ExternalId,
                ProviderId = actor.ProviderId,
                Name = actor.Name,
                Biography = actor.Biography,
                PlaceOfBirth = actor.PlaceOfBirth,
                Birthday = actor.Birthday,
                Deathday = actor.Deathday,
                ProfileImageUrl = actor.ProfileImageUrl,
                Filmography = await EnrichWithStatusAsync(deduped, viewer ?? MediaViewer.Everyone)
            };
        }
        catch (HttpRequestException ex) when (!IsScreen(plugin))
        {
            logger.LogInformation("Discovery provider {ProviderId} could not load a person: {Reason}", providerId, ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Discovery provider {ProviderId} failed to load actor {ExternalId}.", providerId, externalId);
            return null;
        }
    }

    public async Task<IEnumerable<DiscoveryItemVM>> SearchAsync(string query, CancellationToken cancellationToken = default, MediaViewer? viewer = null)
    {
        var results = new List<DiscoveryItemDto>();
        foreach (var plugin in plugins.Where(IsScreen))
        {
            try
            {
                results.AddRange(await plugin.SearchAsync(query, cancellationToken));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Discovery provider {ProviderId} failed search for '{Query}'.", plugin.Id, query);
            }
        }
        return await EnrichWithStatusAsync(results, viewer ?? MediaViewer.Everyone);
    }

    public async Task<IEnumerable<DiscoveryItemVM>> SearchReadingAsync(string section, string query, MediaViewer viewer, CancellationToken cancellationToken = default)
    {
        if (!(await reading.GetSectionsAsync()).Contains(section)) return [];

        var found = new List<DiscoveryItemDto>();
        HttpRequestException? failure = null;
        var answered = false;
        foreach (var plugin in plugins.Where(plugin => plugin.Sections.Contains(section)))
        {
            if (!await plugin.IsConfiguredAsync(cancellationToken)) continue;
            try
            {
                found.AddRange(await plugin.SearchAsync(query, cancellationToken));
                answered = true;
            }
            catch (HttpRequestException ex)
            {
                failure = ex;
                logger.LogInformation("Discovery provider {ProviderId} could not search: {Reason}", plugin.Id, ex.Message);
            }
        }
        if (!answered && failure != null) throw failure;
        return await EnrichWithStatusAsync(found, viewer);
    }

    public async Task<IEnumerable<TheaterDto>> GetShowtimesAsync(string movieTitle, string location, DateTime date, int? maxTheaters)
    {
        var plugin = theaterPlugins.FirstOrDefault();
        if (plugin == null)
        {
            return new List<TheaterDto>();
        }

        try
        {
            return await plugin.GetShowtimesAsync(movieTitle, location, date, maxTheaters);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Theater provider failed showtimes lookup for '{MovieTitle}' near '{Location}'.", movieTitle, location);
            return new List<TheaterDto>();
        }
    }

    public async Task<bool> IsTheaterAutoLoadEnabledAsync()
    {
        var plugin = theaterPlugins.FirstOrDefault();
        return plugin != null && await plugin.IsAutoLoadEnabledAsync();
    }
}
