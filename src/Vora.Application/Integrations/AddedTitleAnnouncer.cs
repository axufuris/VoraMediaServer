using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Integrations;

public interface IAddedTitleAnnouncer
{
    Task<DateTime?> StartAsync(Guid libraryId);

    Task AnnounceAsync(Guid libraryId, DateTime since, Guid? onlyLineageOf = null);
}

public sealed record AddedTitle(Guid Id, ApiMediaType Type, Guid? SeasonId, Guid? ShowId);

public sealed record AddedTitles(IReadOnlyList<AddedTitle> Titles, IReadOnlyList<AlbumAddedData> Albums);

public class AddedTitleAnnouncer(
    IPublicMediaQueries queries,
    IOutgoingWebhookPublisher publisher,
    IMemoryCache cache,
    TimeProvider clock,
    ILogger<AddedTitleAnnouncer> logger) : IAddedTitleAnnouncer
{
    public const int MaxPerPass = 100;

    private static readonly TimeSpan RememberedFor = TimeSpan.FromHours(6);

    public async Task<DateTime?> StartAsync(Guid libraryId)
    {
        var startedAt = clock.GetUtcNow().UtcDateTime;
        return await queries.LibraryHasTitlesAsync(libraryId) ? startedAt : null;
    }

    public async Task AnnounceAsync(Guid libraryId, DateTime since, Guid? onlyLineageOf = null)
    {
        var added = await queries.AddedSinceAsync(libraryId, since, onlyLineageOf);
        var titles = TopMost(added.Titles);

        var announced = 0;
        var left = 0;
        foreach (var title in titles)
        {
            if (AlreadyAnnounced(title.Id)) continue;
            if (announced >= MaxPerPass)
            {
                left++;
                continue;
            }
            Remember(title.Id);
            announced++;
            publisher.Publish(OutgoingWebhookEvents.ItemAdded, new ItemAddedData(title.Type.ToString()), title.Id);
        }

        foreach (var album in added.Albums)
        {
            if (AlreadyAnnounced(album.AlbumId)) continue;
            if (announced >= MaxPerPass)
            {
                left++;
                continue;
            }
            Remember(album.AlbumId);
            announced++;
            publisher.Publish(OutgoingWebhookEvents.ItemAdded, album);
        }

        if (left > 0)
        {
            logger.LogInformation("Library {LibraryId} added more than {Max} titles in one pass; webhooks were told about the first {Max}, and {Left} more were not announced.", libraryId, MaxPerPass, MaxPerPass, left);
        }
    }

    public static List<AddedTitle> TopMost(IReadOnlyList<AddedTitle> titles)
    {
        var ids = titles.Select(t => t.Id).ToHashSet();
        return titles
            .Where(t => t.Type != ApiMediaType.Track)
            .Where(t => !(t.ShowId is { } show && ids.Contains(show)))
            .Where(t => !(t.SeasonId is { } season && ids.Contains(season)))
            .ToList();
    }

    private static string KeyFor(Guid id) => "title-announced:" + id;

    private bool AlreadyAnnounced(Guid id) => cache.TryGetValue(KeyFor(id), out _);

    private void Remember(Guid id) => cache.Set(KeyFor(id), true, RememberedFor);
}
