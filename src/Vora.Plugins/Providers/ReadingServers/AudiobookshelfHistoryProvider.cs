using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.ReadingServers;

public sealed class AudiobookshelfHistoryProvider(IHttpClientFactory clients, IServiceScopeFactory scopes) : ReadingHistoryProviderBase(clients, scopes)
{
    public const string PluginId = "audiobookshelf_history";
    private const int ItemsAtOnce = 50;

    public override string Id => PluginId;
    public override string Name => "Audiobookshelf";
    public override string Description => "Lets people bring the audiobooks and e-books they finished, and their place in the ones they are in, over from an Audiobookshelf server.";
    public override string DocumentationUrl => "https://www.audiobookshelf.org";
    public override IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.Audiobook, LibraryKind.EBook];
    public override string WhereToFindTheKey => "An Audiobookshelf admin makes one for your user under Settings → API Keys.";
    protected override string ExampleAddress => "http://audiobookshelf:13378";
    protected override string OpenPath => "status";

    protected override bool IsThisServer(JsonElement answer) => answer.Text("app") == "audiobookshelf" || answer.Flag("isInit") != null;

    protected override void AddKey(HttpRequestHeaders headers, string key) => headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

    protected override async Task<RequestAnswer<ReadingHistory>> ReadAsync(ReadingServer server, CancellationToken cancellationToken)
    {
        var me = await server.GetAsync("api/me");
        if (me.Value == null) return me.Without<ReadingHistory>();

        var progress = me.Value.Body.Items("mediaProgress")
            .Where(entry => entry.Text("libraryItemId") != null && entry.Text("episodeId") == null && Touched(entry))
            .DistinctBy(entry => entry.Text("libraryItemId"))
            .ToDictionary(entry => entry.Text("libraryItemId") ?? string.Empty);

        var titles = new List<ReadTitle>();
        foreach (var ids in progress.Keys.Chunk(ItemsAtOnce))
        {
            var items = await server.PostAsync("api/items/batch/get", new JsonObject { ["libraryItemIds"] = new JsonArray(ids.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()) });
            if (items.Value == null) return items.Without<ReadingHistory>();
            titles.AddRange(items.Value.Body.Items("libraryItems").Where(item => item.Text("mediaType") is null or "book").Select(item => Read(item, progress)).OfType<ReadTitle>());
        }
        return RequestAnswer<ReadingHistory>.Of(new ReadingHistory(titles));
    }

    private static bool Touched(JsonElement entry) => entry.Flag("isFinished") == true || entry.Decimal("currentTime") > 0 || entry.Decimal("ebookProgress") > 0;

    private static ReadTitle? Read(JsonElement item, Dictionary<string, JsonElement> progress)
    {
        if (item.Text("id") is not { } id || !progress.TryGetValue(id, out var entry)) return null;
        if (item.Child("media") is not { } media || media.Child("metadata") is not { } details || details.Text("title") is not { } title) return null;

        var hasSound = media.Whole("numAudioFiles") > 0 || media.Items("audioFiles").Any();
        var isAudio = hasSound && (entry.Decimal("currentTime") > 0 || !(entry.Decimal("ebookProgress") > 0));
        var length = media.Decimal("duration") is > 0 and var measured ? measured : entry.Decimal("duration");
        var position = entry.Decimal("currentTime") ?? 0;
        return new ReadTitle
        {
            Kind = isAudio ? ReadTitleKind.Audiobook : ReadTitleKind.Book,
            Title = title,
            Authors = details.Items("authors").Select(author => author.Text("name")).OfType<string>().ToList() is { Count: > 0 } authors ? authors : details.Text("authorName") is { } author ? [author] : [],
            Isbn = details.Text("isbn"),
            Asin = details.Text("asin"),
            IsFinished = entry.Flag("isFinished") == true,
            StartedAt = At(entry, "startedAt"),
            FinishedAt = At(entry, "finishedAt"),
            LastReadAt = At(entry, "lastUpdate"),
            Progress = isAudio ? length > 0 ? position / length.Value : 0 : entry.Decimal("ebookProgress") ?? 0,
            PositionSeconds = isAudio ? position : null,
            LengthSeconds = isAudio ? length : null
        };
    }

    private static DateTime? At(JsonElement entry, string name) =>
        entry.Decimal(name) is { } milliseconds and > 0 and < 32_503_680_000_000 ? DateTimeOffset.FromUnixTimeMilliseconds((long)milliseconds).UtcDateTime : null;
}
