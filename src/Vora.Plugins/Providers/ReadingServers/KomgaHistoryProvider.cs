using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.ReadingServers;

public sealed partial class KomgaHistoryProvider(IHttpClientFactory clients, IServiceScopeFactory scopes) : ReadingHistoryProviderBase(clients, scopes)
{
    public const string PluginId = "komga_history";
    private const int PageSize = 500;
    private const int MostPages = 400;
    private const string Epub = "application/epub+zip";
    private const string Pdf = "application/pdf";

    public override string Id => PluginId;
    public override string Name => "Komga";
    public override string Description => "Lets people bring the comics and books they finished, and their page in the ones they are in, over from a Komga server.";
    public override string DocumentationUrl => "https://komga.org";
    public override IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.Comic, LibraryKind.EBook];
    public override string WhereToFindTheKey => "In Komga, open My account, then API keys.";
    protected override string ExampleAddress => "http://komga:25600";
    protected override string OpenPath => "api/v1/claim";

    protected override bool IsThisServer(JsonElement answer) => answer.Flag("isClaimed") != null;

    protected override async Task<RequestAnswer<ReadingHistory>> ReadAsync(ReadingServer server, CancellationToken cancellationToken)
    {
        var titles = new List<ReadTitle>();
        for (var page = 0; page < MostPages; page++)
        {
            var books = await server.PostAsync($"api/v1/books/list?page={page}&size={PageSize}&sort=createdDate,asc", Started());
            if (books.Value == null) return books.Without<ReadingHistory>();
            titles.AddRange(books.Value.Body.Items("content").Select(Read).OfType<ReadTitle>());
            if (books.Value.Body.Flag("last") != false) break;
        }
        return RequestAnswer<ReadingHistory>.Of(new ReadingHistory(titles));
    }

    private static JsonObject Started() => new()
    {
        ["condition"] = new JsonObject { ["anyOf"] = new JsonArray(Status("READ"), Status("IN_PROGRESS")) }
    };

    private static JsonObject Status(string value) => new() { ["readStatus"] = new JsonObject { ["operator"] = "is", ["value"] = value } };

    private static ReadTitle? Read(JsonElement book)
    {
        if (book.Child("readProgress") is not { } read || book.Child("metadata") is not { } details || (details.Text("title") ?? book.Text("name")) is not { } title) return null;
        var pages = book.Child("media")?.Whole("pagesCount") ?? 0;
        var page = Math.Max(0, (read.Whole("page") ?? 1) - 1);
        var isFinished = read.Flag("completed") == true;
        var lastRead = Moment(read, "readDate") ?? Moment(read, "lastModified");
        return new ReadTitle
        {
            Kind = book.Child("media")?.Text("mediaType") switch { Epub => ReadTitleKind.Book, Pdf => ReadTitleKind.Unknown, _ => ReadTitleKind.Comic },
            Title = title,
            Authors = details.Items("authors").Where(author => author.Text("role") is "writer" or "author").Select(author => author.Text("name")).OfType<string>().Distinct().ToList(),
            Isbn = details.Text("isbn"),
            Series = book.Flag("oneshot") == true ? null : book.Text("seriesTitle"),
            Number = details.Text("number"),
            ComicVineId = details.Items("links").Select(link => ComicVineIssue().Match(link.Text("url") ?? string.Empty)).FirstOrDefault(match => match.Success)?.Groups[1].Value,
            Path = book.Text("url"),
            Size = (long?)book.Decimal("sizeBytes"),
            IsFinished = isFinished,
            StartedAt = Moment(read, "created"),
            FinishedAt = isFinished ? lastRead : null,
            LastReadAt = lastRead,
            Progress = pages > 1 ? Math.Min(1, (double)page / (pages - 1)) : 0,
            PageIndex = page
        };
    }

    [GeneratedRegex(@"comicvine\.gamespot\.com/.*?4000-(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex ComicVineIssue();
}
