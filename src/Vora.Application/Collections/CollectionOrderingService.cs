using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Collections;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Collections;

public class CollectionOrderingService(
    ICollectionRepository repository,
    Vora.Application.Media.IMediaRepository mediaRepository,
    IEnumerable<IChronologyProvider> providers,
    IClientNotifier notifier,
    ISystemSettingsRepository settings,
    ILogger<CollectionOrderingService> logger)
{
    public async Task ApplyChronologicalOrderAsync(Guid collectionId, bool force = false, CancellationToken cancellationToken = default)
    {
        var config = await repository.GetChronologyConfigAsync(collectionId);

        if (config == null || string.IsNullOrEmpty(config.SortProviderId))
        {
            return;
        }

        var provider = providers.FirstOrDefault(p => p.Id == config.SortProviderId)
            ?? throw new InvalidOperationException($"Chronology provider '{config.SortProviderId}' not found.");

        if (!await settings.IsPluginOnAsync(provider.Id))
        {
            if (force) throw new InvalidOperationException($"{provider.Name} is switched off on the Plugins page.");

            logger.LogInformation("The timeline of '{Title}' was not synced: {Provider} is switched off on the Plugins page.", config.Title, provider.Name);
            return;
        }

        try
        {
            var collectionItems = await repository.GetCollectionItemsWithMediaAsync(collectionId);
            var signature = ComputeSignature(collectionItems.Select(i => i.MediaItemId));

            // A provider that orders the collection's own items (AI) yields the
            // same result while the item set is unchanged, so skip the paid call
            // on scheduled/background runs. A forced run (the admin explicitly
            // clicking "Sync Timeline") re-orders even when nothing changed, so a
            // new model or updated guardrails can be applied on demand.
            if (!force && provider.OrdersLocalItemsOnly && signature == config.ChronologyItemsSignature)
            {
                await repository.TouchChronologySyncedAtAsync(collectionId);
                return;
            }

            IReadOnlySet<Guid> keptFromAi = provider.IsAiPlugin
                ? await mediaRepository.GetItemsKeptFromAiAsync(collectionItems.Select(i => i.MediaItemId).ToList())
                : new HashSet<Guid>();
            var itemsToOrder = collectionItems.Where(i => !keptFromAi.Contains(i.MediaItemId)).ToList();

            var seasonInfo = await mediaRepository.GetSeasonShowInfoAsync(
                itemsToOrder.Where(i => i.MediaItem is Season).Select(i => i.MediaItemId).ToList());

            var orderingItems = itemsToOrder
                .Select((i, idx) => new CollectionOrderingItemDto
                {
                    Index = idx,
                    LocalId = i.MediaItemId,
                    Title = i.MediaItem.Title,
                    Year = i.MediaItem.ReleaseDate?.Year,
                    MediaType = i.MediaItem is Movie ? "Movie"
                        : i.MediaItem is Season ? "Season"
                        : i.MediaItem is TvShow ? "TvShow"
                        : i.MediaItem is Book ? "Book"
                        : i.MediaItem is ComicSeries ? "ComicSeries"
                        : i.MediaItem is ComicIssue ? "ComicIssue"
                        : "Movie",
                    TmdbId = i.MediaItem.TmdbId,
                    ImdbId = i.MediaItem.ImdbId,
                    ShowTitle = seasonInfo.TryGetValue(i.MediaItemId, out var si) ? si.ShowTitle : null,
                    SeasonNumber = seasonInfo.TryGetValue(i.MediaItemId, out var sn) ? sn.SeasonNumber : (int?)null,
                    Overview = string.IsNullOrWhiteSpace(i.MediaItem.Overview) && seasonInfo.TryGetValue(i.MediaItemId, out var so)
                        ? so.ShowOverview
                        : i.MediaItem.Overview,
                    KnownSetYear = i.InUniverseYearLocked ? i.InUniverseYear : (force ? null : i.InUniverseYear),
                    SetYearLocked = i.InUniverseYearLocked
                })
                .ToList();

            var remoteOrder = orderingItems.Count == 0 && keptFromAi.Count > 0
                ? []
                : await provider.GetChronologicalOrderAsync(config.Title, config.ExternalListId, orderingItems, cancellationToken);

            foreach (var item in itemsToOrder)
            {
                var match = remoteOrder.FirstOrDefault(r =>
                    (r.LocalId != null && r.LocalId == item.MediaItemId)
                    || (!string.IsNullOrEmpty(r.TmdbId) && r.TmdbId == item.MediaItem.TmdbId)
                    || (!string.IsNullOrEmpty(r.ImdbId) && r.ImdbId == item.MediaItem.ImdbId));

                if (match != null)
                {
                    item.SortOrder = match.SortOrder;
                    if (!item.InUniverseYearLocked)
                    {
                        item.InUniverseYear = match.SetYear ?? item.InUniverseYear;
                    }
                }
            }

            if (itemsToOrder.Count < collectionItems.Count)
            {
                PlaceItemsKeptFromAi(itemsToOrder, collectionItems.Where(i => keptFromAi.Contains(i.MediaItemId)));
            }

            await repository.UpdateCollectionItemsAsync(collectionItems);
            await repository.UpdateChronologySignatureAsync(collectionId, signature);

            await notifier.NotifyCollectionUpdatedAsync(collectionId);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to apply chronological order for collection {CollectionId}.", collectionId);
            throw;
        }
    }

    public async Task ReevaluateOrderOnItemAddedAsync(Guid collectionId, CancellationToken cancellationToken = default)
    {
        var config = await repository.GetChronologyConfigAsync(collectionId);
        if (config == null || string.IsNullOrEmpty(config.SortProviderId))
        {
            return;
        }

        // Only re-run the ordering provider when the collection's item set has
        // actually changed since the last order. Unchanged set → the previous
        // order still holds, so skip the (often remote) provider call. The
        // manual "Sync Timeline" path calls ApplyChronologicalOrderAsync
        // directly and is never gated, so remote list re-orders can still be
        // pulled on demand.
        var currentSignature = ComputeSignature(await repository.GetCollectionMediaIdsAsync(collectionId));
        if (currentSignature == config.ChronologyItemsSignature)
        {
            return;
        }

        await ApplyChronologicalOrderAsync(collectionId, force: false, cancellationToken);
    }

    private static void PlaceItemsKeptFromAi(IEnumerable<CollectionItem> ordered, IEnumerable<CollectionItem> kept)
    {
        var timeline = ordered.OrderBy(i => i.SortOrder).ToList();

        foreach (var item in kept.OrderBy(i => i.MediaItem.ReleaseDate ?? DateOnly.MaxValue).ThenBy(i => i.MediaItem.Title))
        {
            if (!item.InUniverseYearLocked) item.InUniverseYear = null;

            var next = item.InUniverseYear is { } year ? timeline.FindIndex(i => i.InUniverseYear > year) : -1;
            timeline.Insert(next < 0 ? timeline.Count : next, item);
        }

        for (var position = 0; position < timeline.Count; position++)
        {
            timeline[position].SortOrder = position + 1;
        }
    }

    private static string ComputeSignature(IEnumerable<Guid> mediaItemIds)
    {
        var joined = string.Join(",", mediaItemIds.OrderBy(x => x));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(joined)));
    }
}
