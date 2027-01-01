using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;
using Vora.Plugins.Providers.RequestServers;

namespace Vora.Plugins.Providers.LazyLibrarian;

public sealed class LazyLibrarianRequestProvider(IHttpClientFactory clients, ILogger<LazyLibrarianRequestProvider> logger) : ReadingRequestProviderBase(logger)
{
    public const string PluginId = "lazylibrarian_requester";
    public const string MediaType = "Book";
    private const string ServerName = "LazyLibrarian";
    private const string NotFromServer = $"The answer didn't come from {ServerName}. Check the address and URL base.";
    private const string NeedsFullKey = $"That is {ServerName}'s read-only key. Requests need its full API key.";
    private const int MostTitles = 50;
    private static readonly IReadOnlyList<BookFormat> BothFormats = [BookFormat.EBook, BookFormat.Audiobook];
    private static readonly IReadOnlyList<(string Status, RequestStage Stage)> Statuses =
    [
        ("Wanted", RequestStage.Searching),
        ("Snatched", RequestStage.Downloading),
        ("Open", RequestStage.Available),
        ("Have", RequestStage.Available),
    ];

    public override string Id => PluginId;
    public override string Name => ServerName;
    public override string Description => "Sends e-book and audiobook requests to LazyLibrarian, follows them, and reads the dates of the books it is looking for.";
    public override string DocumentationUrl => "https://lazylibrarian.gitlab.io/";
    public override IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.EBook, LibraryKind.Audiobook];
    public override string[] SupportedMediaTypes => [MediaType, nameof(BookFormat.EBook), nameof(BookFormat.Audiobook)];
    public override int DefaultPort => 5299;

    public override async Task<PluginConnectionTestResult> TestConnectionAsync(RequestServerConnection server, CancellationToken cancellationToken = default)
    {
        var answer = await GetChoicesAsync(server, cancellationToken);
        return answer.Value == null ? PluginConnectionTestResult.Fail(answer.Message ?? string.Empty) : PluginConnectionTestResult.Ok($"Connected to {ServerName}");
    }

    public override async Task<RequestAnswer<RequestServerChoices>> GetChoicesAsync(RequestServerConnection server, CancellationToken cancellationToken = default)
    {
        var version = await CallAsync(server, "getVersion", null, cancellationToken);
        if (version.Value == null) return version.Without<RequestServerChoices>();
        if (version.Value.Body.Child("current_version") == null) return RequestAnswer<RequestServerChoices>.Failed(RequestProblem.UnexpectedAnswer, NotFromServer);
        var mayChange = await CallAsync(server, "readCFG", "name=BOOK_API&group=API", cancellationToken);
        return mayChange.Value == null ? mayChange.Without<RequestServerChoices>() : RequestAnswer<RequestServerChoices>.Of(new RequestServerChoices([], []));
    }

    public override async Task<RequestAnswer<IReadOnlyList<RequestTitle>>> FindTitlesAsync(RequestServerConnection server, string search, CancellationToken cancellationToken = default)
    {
        var words = search.Trim();
        if (words.Length == 0) return RequestAnswer<IReadOnlyList<RequestTitle>>.Of([]);
        var answer = await ListAsync(server, "findBook", $"name={Uri.EscapeDataString(words)}", cancellationToken);
        if (answer.Value == null) return answer.Without<IReadOnlyList<RequestTitle>>();
        return RequestAnswer<IReadOnlyList<RequestTitle>>.Of(answer.Value.Body.List()
            .OrderByDescending(book => book.Decimal("highest_fuzz") ?? 0)
            .Select(book => (Id: LazyLibrarianBookId.Write(book.Text("bookid"), book.Text("source")), Title: book.Text("bookname"), Book: book))
            .Where(found => found.Id != null && found.Title != null)
            .DistinctBy(found => found.Id)
            .Take(MostTitles)
            .Select(found => new RequestTitle
            {
                Id = found.Id!,
                Title = found.Title!,
                Creator = found.Book.Text("authorname"),
                Year = YearOf(found.Book.Text("bookdate")),
                Publisher = found.Book.Text("bookpub"),
                Description = CatalogText.FromHtml(found.Book.Text("bookdesc")),
                CoverUrl = RequestServerJson.WebAddress(found.Book.Text("bookimg")),
                Formats = BothFormats,
            })
            .ToList());
    }

    public override async Task<IReadOnlyList<RequestPartResult>> RequestAsync(RequestServerConnection server, ReadingRequest request, string settingsJson, CancellationToken cancellationToken = default)
    {
        var settings = RequestServerJson.Settings(settingsJson);
        var results = new List<RequestPartResult>();
        foreach (var format in RequestedFormats.For(settings, request))
        {
            var failure = LazyLibrarianBookId.Read(request.Id) is { } id
                ? await RequestFormatAsync(server, id, format, settings.Flag("searchOnAdd") ?? true, cancellationToken)
                : (RequestProblem.NotFound, $"{ServerName} can't look this book up: its id isn't one {ServerName} knows.");
            results.Add(new RequestPartResult { Format = format, Problem = failure?.Problem ?? RequestProblem.None, Message = failure?.Message });
        }
        return results;
    }

    public override async Task<RequestAnswer<IReadOnlyList<RequestPartState>>> GetStateAsync(RequestServerConnection server, ReadingRequest request, CancellationToken cancellationToken = default)
    {
        var states = new List<RequestPartState>();
        foreach (var format in request.Formats.Count == 0 ? BothFormats : request.Formats.Distinct())
        {
            if (LazyLibrarianBookId.Read(request.Id) is not { } id)
            {
                states.Add(new RequestPartState { Format = format, Stage = RequestStage.NotRequested });
                continue;
            }
            var state = await FormatStateAsync(server, id, format, cancellationToken);
            if (state.Value == null) return state.Without<IReadOnlyList<RequestPartState>>();
            states.Add(state.Value);
        }
        return RequestAnswer<IReadOnlyList<RequestPartState>>.Of(states);
    }

    public override async Task<RequestAnswer<IReadOnlyList<UpcomingRelease>>> GetUpcomingAsync(RequestServerConnection server, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var releases = new List<UpcomingRelease>();
        foreach (var format in BothFormats)
        {
            var wanted = await ListAsync(server, "getAllBooks", $"{StatusName(format)}=Wanted", cancellationToken);
            if (wanted.Value == null) return wanted.Without<IReadOnlyList<UpcomingRelease>>();
            foreach (var book in wanted.Value.Body.List().Where(book => HasStatus(book, format, "Wanted")))
            {
                if (LazyLibrarianBookId.Write(book.Text("BookID"), null) is not { } id || book.Text("BookName") is not { } title || book.Date("BookDate") is not { } date || date < from || date > to) continue;
                releases.Add(new UpcomingRelease { Id = $"{id}_{format}", TitleId = id, Title = title, SubTitle = book.Text("AuthorName"), Date = date, Format = format, CoverUrl = RequestServerJson.WebAddress(book.Text("BookImg")) });
            }
        }
        return RequestAnswer<IReadOnlyList<UpcomingRelease>>.Of(releases);
    }

    private async Task<(RequestProblem Problem, string? Message)?> RequestFormatAsync(RequestServerConnection server, LazyLibrarianBookId id, BookFormat format, bool searches, CancellationToken cancellationToken)
    {
        var query = $"{id.Query}&type={TypeName(format)}";
        var queued = await CallAsync(server, "queueBook", query, cancellationToken);
        if (queued.Value == null) return (queued.Problem, queued.Message);
        if (IsUnknownId(queued.Value))
        {
            var added = await CallAsync(server, "addBook", $"{id.Query}&wait=1", cancellationToken);
            if (added.Value == null)
                return added.Problem == RequestProblem.Unreachable ? (RequestProblem.Busy, $"{ServerName} is still adding this book. Send the request again in a few minutes.") : (added.Problem, added.Message);
            queued = await CallAsync(server, "queueBook", query, cancellationToken);
            if (queued.Value == null) return (queued.Problem, queued.Message);
            if (IsUnknownId(queued.Value)) return (RequestProblem.NotFound, $"{ServerName} didn't add this book. Its own filters, such as the languages it accepts, may leave it out.");
        }

        var said = queued.Value.Body.AsText();
        if (said?.StartsWith("Not queued", StringComparison.OrdinalIgnoreCase) == true) return null;
        if (said != "OK") return (RequestProblem.Refused, $"{ServerName}: {RequestServerHttp.Shorten(said ?? "it didn't take the request")}");
        if (searches) await SearchAsync(server, query, cancellationToken);
        return null;
    }

    private async Task SearchAsync(RequestServerConnection server, string query, CancellationToken cancellationToken)
    {
        var answer = await CallAsync(server, "searchBook", query, cancellationToken);
        if (answer.Value == null || answer.Value.Body.AsText() != "OK")
            logger.LogWarning("{Server} took the request but didn't start a search: {Reason}", ServerName, answer.Message ?? answer.Value?.Body.AsText());
    }

    private async Task<RequestAnswer<RequestPartState>> FormatStateAsync(RequestServerConnection server, LazyLibrarianBookId id, BookFormat format, CancellationToken cancellationToken)
    {
        foreach (var (status, stage) in Statuses)
        {
            var books = await ListAsync(server, "getAllBooks", $"{StatusName(format)}={status}", cancellationToken);
            if (books.Value == null) return books.Without<RequestPartState>();
            if (!books.Value.Body.List().Any(book => book.Text("BookID") == id.Value && HasStatus(book, format, status))) continue;
            return RequestAnswer<RequestPartState>.Of(stage == RequestStage.Downloading
                ? await DownloadAsync(server, id, format, cancellationToken)
                : new RequestPartState { Format = format, Stage = stage });
        }
        return RequestAnswer<RequestPartState>.Of(new RequestPartState { Format = format, Stage = RequestStage.NotRequested });
    }

    private async Task<RequestPartState> DownloadAsync(RequestServerConnection server, LazyLibrarianBookId id, BookFormat format, CancellationToken cancellationToken)
    {
        var downloads = await CallAsync(server, "getDownloadProgress", null, cancellationToken);
        var download = (downloads.Value?.Body ?? default).Child("Data")?.List()
            .FirstOrDefault(item => item.Text("BookID") == id.Value && string.Equals(item.Text("AuxInfo"), TypeName(format), StringComparison.OrdinalIgnoreCase)) ?? default;
        if (download.Flag("finished") == true) return new RequestPartState { Format = format, Stage = RequestStage.Importing };
        return new RequestPartState { Format = format, Stage = RequestStage.Downloading, Percent = download.Whole("progress") is >= 0 and var percent ? Math.Min(percent, 100) : null };
    }

    private async Task<RequestAnswer<RequestServerReply>> ListAsync(RequestServerConnection server, string command, string query, CancellationToken cancellationToken)
    {
        var answer = await CallAsync(server, command, query, cancellationToken);
        if (answer.Value == null || answer.Value.Body.ValueKind == JsonValueKind.Array) return answer;
        return RequestAnswer<RequestServerReply>.Failed(RequestProblem.UnexpectedAnswer, answer.Value.Body.AsText() is { } said ? $"{ServerName}: {RequestServerHttp.Shorten(said)}" : NotFromServer);
    }

    private Task<RequestAnswer<RequestServerReply>> CallAsync(RequestServerConnection server, string command, string? query, CancellationToken cancellationToken)
    {
        var address = $"{server.BaseUrl}/api?apikey={Uri.EscapeDataString(server.ApiKey)}&cmd={command}{(query == null ? string.Empty : $"&{query}")}";
        return RequestServerHttp.SendAsync(clients, ServerName, HttpMethod.Get, address, null, null, Judge, cancellationToken, readsText: true);
    }

    private static (RequestProblem, string)? Judge(HttpStatusCode status, JsonElement body)
    {
        if (body.AsText() is "Incorrect API key") return (RequestProblem.KeyRefused, $"{ServerName} refused the API key.");
        if (body.Flag("Success") != false) return null;
        var error = body.Child("Error") ?? default;
        var reason = error.Text("Message") ?? "it refused the request";
        if (reason.Contains("read-only api access key", StringComparison.OrdinalIgnoreCase)) return (RequestProblem.KeyRefused, NeedsFullKey);
        return error.Whole("Code") switch
        {
            400 or 401 => (RequestProblem.KeyRefused, $"{ServerName} refused the API key."),
            501 or 503 => (RequestProblem.NotSetUp, $"Turn on the API and generate a key in {ServerName} under Config, Interface."),
            _ => (RequestProblem.Refused, $"{ServerName}: {RequestServerHttp.Shorten(reason)}"),
        };
    }

    private static bool IsUnknownId(RequestServerReply reply) => reply.Body.AsText()?.StartsWith("Invalid id", StringComparison.OrdinalIgnoreCase) == true;

    private static bool HasStatus(JsonElement book, BookFormat format, string status) =>
        string.Equals(format == BookFormat.EBook ? book.Text("Status") : book.Text("AudioStatus") ?? book.Text("audiostatus"), status, StringComparison.OrdinalIgnoreCase);

    private static string StatusName(BookFormat format) => format == BookFormat.EBook ? "status" : "audiostatus";
    private static string TypeName(BookFormat format) => format == BookFormat.EBook ? "eBook" : "AudioBook";
    private static int? YearOf(string? date) => date is { Length: >= 4 } && int.TryParse(date[..4], out var year) && year > 1 ? year : null;
}
