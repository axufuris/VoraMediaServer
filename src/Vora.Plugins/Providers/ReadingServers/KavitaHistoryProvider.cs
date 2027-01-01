using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.ReadingServers;

public sealed class KavitaHistoryProvider(IHttpClientFactory clients, IServiceScopeFactory scopes) : ReadingHistoryProviderBase(clients, scopes)
{
    public const string PluginId = "kavita_history";
    private const int PageSize = 200;
    private const int MostPages = 500;
    private const int SeriesAtOnce = 4;
    private const int ReadProgress = 20;
    private const int GreaterThan = 1;
    private const int And = 1;
    private const int Epub = 3;
    private const int Pdf = 4;
    private const double NotANumber = 50_000;

    public override string Id => PluginId;
    public override string Name => "Kavita";
    public override string Description => "Lets people bring the comics, manga and books they finished, and their page in the ones they are in, over from a Kavita server.";
    public override string DocumentationUrl => "https://www.kavitareader.com";
    public override IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.Comic, LibraryKind.EBook];
    public override string WhereToFindTheKey => "In Kavita, open your user settings, then Auth keys.";
    protected override string ExampleAddress => "http://kavita:5000";
    protected override string OpenPath => "api/Admin/exists";

    protected override bool IsThisServer(JsonElement answer) => answer.ValueKind is JsonValueKind.True or JsonValueKind.False;

    protected override async Task<RequestAnswer<ReadingHistory>> ReadAsync(ReadingServer server, CancellationToken cancellationToken)
    {
        var started = new Dictionary<int, JsonElement>();
        for (var page = 1; page <= MostPages; page++)
        {
            var series = await server.PostAsync($"api/Series/all-v2?PageNumber={page}&PageSize={PageSize}", Started());
            if (series.Value == null) return series.Without<ReadingHistory>();
            var isNew = false;
            foreach (var entry in series.Value.Body.ValueKind == JsonValueKind.Array ? series.Value.Body.EnumerateArray() : [])
            {
                if (entry.Whole("id") is not { } id || entry.Whole("pagesRead") is not > 0) continue;
                isNew |= started.TryAdd(id, entry);
            }
            if (!isNew) break;
        }

        var titles = new List<ReadTitle>();
        foreach (var group in started.Chunk(SeriesAtOnce))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var answers = await Task.WhenAll(group.Select(async entry => (Series: entry.Value, Volumes: await server.GetAsync($"api/Series/volumes?seriesId={entry.Key.ToString(CultureInfo.InvariantCulture)}"))));
            foreach (var (series, volumes) in answers)
            {
                if (volumes.Value == null) return volumes.Without<ReadingHistory>();
                titles.AddRange(Read(series, volumes.Value.Body));
            }
        }
        return RequestAnswer<ReadingHistory>.Of(new ReadingHistory(titles));
    }

    private static JsonObject Started() => new()
    {
        ["id"] = 0,
        ["name"] = string.Empty,
        ["entityType"] = 0,
        ["limitTo"] = 0,
        ["combination"] = And,
        ["statements"] = new JsonArray(new JsonObject { ["field"] = ReadProgress, ["comparison"] = GreaterThan, ["value"] = "0" })
    };

    private static IEnumerable<ReadTitle> Read(JsonElement series, JsonElement volumes)
    {
        if (series.Text("name") is not { } name || volumes.ValueKind != JsonValueKind.Array) return [];
        var chapters = volumes.EnumerateArray().SelectMany(volume => volume.Items("chapters").Select(chapter => (Volume: volume, Chapter: chapter))).ToList();
        var format = series.Whole("format");
        var kind = format switch { Epub => ReadTitleKind.Book, Pdf => ReadTitleKind.Unknown, _ => ReadTitleKind.Comic };
        var rating = kind != ReadTitleKind.Comic && chapters.Count == 1 && series.Flag("hasUserRated") != false && series.Decimal("userRating") is > 0 and <= 5 and var stars ? (decimal?)stars * 2 : null;
        return chapters.Where(row => row.Chapter.Whole("pagesRead") > 0).Select(row => Read(name, row.Volume, row.Chapter, kind, rating));
    }

    private static ReadTitle Read(string series, JsonElement volume, JsonElement chapter, ReadTitleKind kind, decimal? rating)
    {
        var pages = chapter.Whole("pages") ?? 0;
        var read = chapter.Whole("pagesRead") ?? 0;
        var isFinished = pages > 0 && read >= pages;
        var lastRead = Moment(chapter, "lastReadingProgressUtc");
        var file = chapter.Items("files").FirstOrDefault();
        return new ReadTitle
        {
            Kind = kind,
            Title = chapter.Text("titleName") ?? series,
            Authors = chapter.Items("writers").Select(writer => writer.Text("name")).OfType<string>().ToList(),
            Isbn = chapter.Text("isbn"),
            Series = series,
            Number = chapter.Flag("isSpecial") != true && IsNumber(chapter.Decimal("minNumber")) ? chapter.Text("range") ?? chapter.Text("minNumber") : null,
            Volume = volume.Decimal("minNumber") is { } number && IsNumber(number) && double.IsInteger(number) ? (int)number : null,
            ComicVineId = chapter.Text("comicVineId"),
            Path = file.ValueKind == JsonValueKind.Object ? file.Text("filePath") : null,
            Size = file.ValueKind == JsonValueKind.Object ? (long?)file.Decimal("bytes") : null,
            IsFinished = isFinished,
            FinishedAt = isFinished ? lastRead : null,
            LastReadAt = lastRead,
            Progress = pages > 0 ? Math.Min(1, (double)read / pages) : 0,
            PageIndex = Math.Max(0, Math.Min(read, pages - 1)),
            Rating = rating
        };
    }

    private static bool IsNumber(double? number) => number is > -NotANumber and < NotANumber;
}
