using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;
using Vora.Plugins.Providers.RequestServers;

namespace Vora.Plugins.Providers.Chaptarr;

public sealed class ChaptarrRequestProvider(IHttpClientFactory clients, ILogger<ChaptarrRequestProvider> logger) : ReadingRequestProviderBase(logger)
{
    public const string PluginId = "chaptarr_requester";
    public const string MediaType = "Book";
    private const string ServerName = "Chaptarr";
    private const int BooksAtATime = 100;
    private static readonly IReadOnlyList<BookFormat> BothFormats = [BookFormat.EBook, BookFormat.Audiobook];

    public override string Id => PluginId;
    public override string Name => ServerName;
    public override string Description => "Sends e-book and audiobook requests to Chaptarr, follows them, and reads its upcoming books.";
    public override string DocumentationUrl => "https://github.com/Chaptarr/chaptarr";
    public override IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.EBook, LibraryKind.Audiobook];
    public override string[] SupportedMediaTypes => [MediaType, nameof(BookFormat.EBook), nameof(BookFormat.Audiobook)];
    public override int DefaultPort => 8789;

    public override async Task<PluginConnectionTestResult> TestConnectionAsync(RequestServerConnection server, CancellationToken cancellationToken = default)
    {
        var answer = await GetAsync(server, "system/status", cancellationToken);
        if (answer.Value == null) return PluginConnectionTestResult.Fail(answer.Message ?? string.Empty);
        var app = answer.Value.Body.Text("appName");
        return string.Equals(app, ServerName, StringComparison.OrdinalIgnoreCase)
            ? PluginConnectionTestResult.Ok($"Connected to {ServerName} {answer.Value.Body.Text("version")}".TrimEnd())
            : PluginConnectionTestResult.Fail(app == null ? $"The answer didn't come from {ServerName}. Check the address and URL base." : $"That address is {RequestServerHttp.Shorten(app)}, not {ServerName}.");
    }

    public override async Task<RequestAnswer<RequestServerChoices>> GetChoicesAsync(RequestServerConnection server, CancellationToken cancellationToken = default)
    {
        var folders = await GetAsync(server, "rootfolder", cancellationToken);
        if (folders.Value == null) return folders.Without<RequestServerChoices>();
        var profiles = new List<RequestServerChoice>();
        foreach (var format in BothFormats)
        {
            var answer = await GetAsync(server, $"qualityprofile?mediaType={Scope(format)}", cancellationToken);
            if (answer.Value == null) return answer.Without<RequestServerChoices>();
            profiles.AddRange(answer.Value.Body.List()
                .Where(profile => profile.Text("id") != null)
                .Select(profile => new RequestServerChoice(profile.Text("id")!, profile.Text("name") ?? profile.Text("id")!, [format])));
        }
        return RequestAnswer<RequestServerChoices>.Of(new RequestServerChoices(
            folders.Value.Body.List()
                .Where(folder => folder.Text("path") != null)
                .Select(folder => new RequestServerChoice(folder.Text("path")!, folder.Text("path")!, FolderFormats(folder.Whole("folderType"))))
                .ToList(),
            profiles));
    }

    public override async Task<RequestAnswer<IReadOnlyList<RequestTitle>>> FindTitlesAsync(RequestServerConnection server, string search, CancellationToken cancellationToken = default)
    {
        var words = search.Trim();
        if (words.Length == 0) return RequestAnswer<IReadOnlyList<RequestTitle>>.Of([]);
        var answer = await GetAsync(server, $"book/lookup?term={Uri.EscapeDataString(words)}", cancellationToken);
        if (answer.Value == null) return answer.Without<IReadOnlyList<RequestTitle>>();
        return RequestAnswer<IReadOnlyList<RequestTitle>>.Of(answer.Value.Body.List()
            .Select(book => (Id: ChaptarrBookIds.Of(book), Format: FormatOf(book), Book: book))
            .Where(row => row.Id != null && row.Format != null && row.Book.Text("title") != null)
            .GroupBy(row => row.Id!, StringComparer.OrdinalIgnoreCase)
            .Select(rows => Title(rows.Key, rows.Select(row => (row.Format!.Value, row.Book)).ToList()))
            .ToList());
    }

    public override async Task<IReadOnlyList<RequestPartResult>> RequestAsync(RequestServerConnection server, ReadingRequest request, string settingsJson, CancellationToken cancellationToken = default)
    {
        var settings = ChaptarrSettings.Read(settingsJson);
        var results = new List<RequestPartResult>();
        foreach (var format in settings.FormatsFor(request))
        {
            var failure = await RequestFormatAsync(server, request.Id, format, settings, cancellationToken);
            results.Add(new RequestPartResult { Format = format, Problem = failure?.Problem ?? RequestProblem.None, Message = failure?.Message });
        }
        return results;
    }

    public override async Task<RequestAnswer<IReadOnlyList<RequestPartState>>> GetStateAsync(RequestServerConnection server, ReadingRequest request, CancellationToken cancellationToken = default)
    {
        var states = new List<RequestPartState>();
        foreach (var format in request.Formats.Count == 0 ? BothFormats : request.Formats.Distinct())
        {
            var state = await FormatStateAsync(server, request.Id, format, cancellationToken);
            if (state.Value == null) return state.Without<IReadOnlyList<RequestPartState>>();
            states.Add(state.Value);
        }
        return RequestAnswer<IReadOnlyList<RequestPartState>>.Of(states);
    }

    public override async Task<RequestAnswer<IReadOnlyList<UpcomingRelease>>> GetUpcomingAsync(RequestServerConnection server, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var answer = await GetAsync(server, $"calendar?start={from:yyyy-MM-dd}&end={to.AddDays(1):yyyy-MM-dd}&unmonitored=false&includeAuthor=true", cancellationToken);
        if (answer.Value == null) return answer.Without<IReadOnlyList<UpcomingRelease>>();
        var releases = new List<UpcomingRelease>();
        foreach (var book in answer.Value.Body.List())
        {
            if (ChaptarrBookIds.Of(book) is not { } id || FormatOf(book) is not { } format || book.Text("title") is not { } title || book.Date("releaseDate") is not { } date || date < from || date > to) continue;
            releases.Add(new UpcomingRelease { Id = $"{id}_{Scope(format)}", TitleId = id, Title = title, SubTitle = Author(book), Date = date, Format = format, CoverUrl = Cover(book), SeriesNames = SeriesOf(book).Select(series => series.Name).ToList(), IsOnServer = HasFiles(book) });
        }
        return RequestAnswer<IReadOnlyList<UpcomingRelease>>.Of(releases);
    }

    public override async Task<RequestAnswer<IReadOnlyList<ServerBookFile>>> GetBookFilesAsync(RequestServerConnection server, CancellationToken cancellationToken = default)
    {
        var books = await GetAsync(server, "book", cancellationToken);
        if (books.Value == null) return books.Without<IReadOnlyList<ServerBookFile>>();
        var workIds = books.Value.Body.List()
            .Where(book => IsLocal(book) && HasFiles(book))
            .Select(book => (Id: book.Whole("id"), WorkIds: ChaptarrBookIds.OfWork(book)))
            .Where(book => book.WorkIds.Count > 0)
            .DistinctBy(book => book.Id)
            .ToDictionary(book => book.Id.GetValueOrDefault(), book => book.WorkIds);

        var files = new List<ServerBookFile>();
        foreach (var some in workIds.Keys.Chunk(BooksAtATime))
        {
            var answer = await GetAsync(server, $"bookfile?{string.Join('&', some.Select(id => $"bookId={id}"))}", cancellationToken);
            if (answer.Problem == RequestProblem.NotFound) continue;
            if (answer.Value == null) return answer.Without<IReadOnlyList<ServerBookFile>>();
            foreach (var file in answer.Value.Body.List())
            {
                if (file.Text("path") is { } path && workIds.TryGetValue(file.Whole("bookId").GetValueOrDefault(), out var ids)) files.Add(new ServerBookFile(path, long.TryParse(file.Text("size"), out var size) ? size : null, ids));
            }
        }
        return RequestAnswer<IReadOnlyList<ServerBookFile>>.Of(files);
    }

    private async Task<(RequestProblem Problem, string Message)?> RequestFormatAsync(RequestServerConnection server, string requestedId, BookFormat format, ChaptarrSettings settings, CancellationToken cancellationToken)
    {
        var found = await FindAsync(server, requestedId, format, cancellationToken);
        if (found.Value == null) return (found.Problem, found.Message ?? string.Empty);
        var rows = found.Value;
        if (rows.Count == 0) return (RequestProblem.NotFound, $"{ServerName} can't find {(format == BookFormat.EBook ? "an e-book" : "an audiobook")} of this title.");
        if (rows.Any(row => IsLocal(row) && (HasFiles(row) || row.Flag("monitored") == true))) return null;
        if (rows.Count(IsLocal) > 1) return (RequestProblem.Ambiguous, $"{ServerName} has more than one copy of this book. Choose one in {ServerName}.");

        var profile = await QualityProfileAsync(server, format, settings, cancellationToken);
        if (JsonNode.Parse(rows[0].GetRawText()) is not JsonObject book) return (RequestProblem.UnexpectedAnswer, $"{ServerName} sent an answer Vora can't read.");
        Fill(book, format, settings, profile);
        var answer = await SendAsync(server, HttpMethod.Post, $"book?mediaType={Scope(format)}", book, cancellationToken, AnyAcceptedAnswer);
        return answer.Value == null ? (answer.Problem, answer.Message ?? string.Empty) : null;
    }

    private static void Fill(JsonObject book, BookFormat format, ChaptarrSettings settings, int? profile)
    {
        var scope = Scope(format);
        book["mediaType"] = scope;
        book["monitored"] = true;
        book[$"{scope}Monitored"] = true;
        book.ObjectIn("addOptions")["searchForNewBook"] = settings.SearchOnAdd;
        var author = book.ObjectIn("author");
        author["monitored"] = true;
        author[$"{scope}Monitored"] = true;
        author[$"{scope}MonitorNewItems"] = settings.MonitorNewBooks ? "new" : "none";
        if (settings.RootFolder(format) is { } folder) author[$"{scope}RootFolderPath"] = folder;
        if (profile is { } id) author[$"{scope}QualityProfileId"] = id;
        var options = author.ObjectIn("addOptions");
        options["monitor"] = "none";
        options["searchForMissingBooks"] = false;
    }

    private async Task<int?> QualityProfileAsync(RequestServerConnection server, BookFormat format, ChaptarrSettings settings, CancellationToken cancellationToken)
    {
        if (settings.ChosenQualityProfile is { } chosen)
        {
            var profiles = await GetAsync(server, $"qualityprofile?mediaType={Scope(format)}", cancellationToken);
            if (profiles.Value?.Body.List().Any(profile => profile.Whole("id") == chosen) == true) return chosen;
        }
        return settings.QualityProfile(format) ?? await RootFolderProfileAsync(server, format, settings.RootFolder(format), cancellationToken);
    }

    private async Task<int?> RootFolderProfileAsync(RequestServerConnection server, BookFormat format, string? chosenFolder, CancellationToken cancellationToken)
    {
        var folders = await GetAsync(server, $"rootfolder?mediaType={Scope(format)}", cancellationToken);
        if (folders.Value == null) return null;
        var profileName = $"{Scope(format)}QualityProfileId";
        var usable = folders.Value.Body.List().Where(folder => folder.Whole(profileName) > 0).ToList();
        var chosen = chosenFolder == null
            ? usable.OrderByDescending(folder => folder.Flag(format == BookFormat.EBook ? "isEffectiveDefaultEbook" : "isEffectiveDefaultAudiobook") == true)
            : usable.Where(folder => folder.Text("path")?.TrimEnd('/', '\\') == chosenFolder.TrimEnd('/', '\\'));
        return chosen.Select(folder => folder.Whole(profileName)).FirstOrDefault();
    }

    private async Task<RequestAnswer<RequestPartState>> FormatStateAsync(RequestServerConnection server, string requestedId, BookFormat format, CancellationToken cancellationToken)
    {
        var found = await FindAsync(server, requestedId, format, cancellationToken);
        if (found.Value == null) return found.Without<RequestPartState>();
        var local = found.Value.Where(IsLocal).ToList();
        if (local.Count == 0) return await PendingStateAsync(server, requestedId, found.Value, format, cancellationToken);
        if (local.Any(HasFiles)) return State(format, RequestStage.Available);

        var ids = string.Join('&', local.Select(row => $"bookIds={row.Whole("id")}"));
        var queue = await GetAsync(server, $"queue/details?{ids}&includeBook=false&mediaType={Scope(format)}", cancellationToken);
        if (queue.Value == null) return queue.Without<RequestPartState>();
        var downloads = queue.Value.Body.List().Select(item => Download(item, format)).OfType<RequestPartState>().OrderByDescending(Progress).ToList();
        if (downloads.Count > 0) return RequestAnswer<RequestPartState>.Of(downloads[0]);
        return State(format, local.Any(row => row.Flag("monitored") == true) ? RequestStage.Searching : RequestStage.NotRequested);
    }

    private async Task<RequestAnswer<RequestPartState>> PendingStateAsync(RequestServerConnection server, string requestedId, IReadOnlyList<JsonElement> rows, BookFormat format, CancellationToken cancellationToken)
    {
        var pending = await GetAsync(server, "pendingauthorimport", cancellationToken);
        if (pending.Value == null) return pending.Without<RequestPartState>();
        var ids = rows.Select(ChaptarrBookIds.Of).Append(ChaptarrBookIds.Clean(requestedId)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var isWaiting = pending.Value.Body.List().Any(author => author.Texts($"{Scope(format)}BooksToMonitor").Any(ids.Contains));
        return State(format, isWaiting ? RequestStage.Requested : RequestStage.NotRequested);
    }

    private async Task<RequestAnswer<IReadOnlyList<JsonElement>>> FindAsync(RequestServerConnection server, string requestedId, BookFormat format, CancellationToken cancellationToken)
    {
        if (ChaptarrBookIds.Clean(requestedId) is not { } id)
            return RequestAnswer<IReadOnlyList<JsonElement>>.Failed(RequestProblem.NotFound, $"{ServerName} can't look this book up: its id isn't one {ServerName} knows.");
        var answer = await GetAsync(server, $"book/lookup?term={Uri.EscapeDataString(id)}&mediaType={Scope(format)}", cancellationToken);
        return answer.Value == null
            ? answer.Without<IReadOnlyList<JsonElement>>()
            : RequestAnswer<IReadOnlyList<JsonElement>>.Of(answer.Value.Body.List().Where(book => FormatOf(book) == format && ChaptarrBookIds.Matches(book, id)).ToList());
    }

    private Task<RequestAnswer<RequestServerReply>> GetAsync(RequestServerConnection server, string path, CancellationToken cancellationToken) =>
        SendAsync(server, HttpMethod.Get, path, null, cancellationToken, (_, _) => null);

    private Task<RequestAnswer<RequestServerReply>> SendAsync(RequestServerConnection server, HttpMethod method, string path, JsonNode? body, CancellationToken cancellationToken, Func<HttpStatusCode, JsonElement, (RequestProblem, string)?> judge) =>
        RequestServerHttp.SendAsync(clients, ServerName, method, $"{server.BaseUrl}/api/v1/{path}", server.ApiKey, body, judge, cancellationToken);

    private static (RequestProblem, string)? AnyAcceptedAnswer(HttpStatusCode status, JsonElement body) =>
        status == HttpStatusCode.Conflict && body.Items("candidates").Any()
            ? (RequestProblem.Ambiguous, $"{ServerName} has more than one match for this book. Choose one in {ServerName}.")
            : null;

    private static RequestTitle Title(string id, IReadOnlyList<(BookFormat Format, JsonElement Book)> rows)
    {
        var book = rows[0].Book;
        var local = rows.Where(row => IsLocal(row.Book) && HasFiles(row.Book)).Select(row => row.Format).Distinct().Order().ToList();
        return new RequestTitle
        {
            Id = id,
            Title = book.Text("title") ?? string.Empty,
            Creator = Author(book),
            Year = rows.Select(row => row.Book.Date("releaseDate")?.Year).FirstOrDefault(year => year > 1),
            Description = CatalogText.FromHtml(book.Text("overview")),
            CoverUrl = rows.Select(row => Cover(row.Book)).FirstOrDefault(cover => cover != null),
            Series = rows.Select(row => SeriesOf(row.Book)).FirstOrDefault(series => series.Count > 0) ?? [],
            Formats = rows.Select(row => row.Format).Distinct().Order().ToList(),
            FormatsOnServer = local,
            IsOnServer = local.Count > 0,
        };
    }

    private static List<SeriesPlace> SeriesOf(JsonElement book) => (book.Texts("seriesLabels") is var labels && labels.Any() ? labels : [book.Text("seriesTitle") ?? string.Empty])
        .Select(label => label.Trim())
        .Where(label => label.Length > 0)
        .Select(series => series.LastIndexOf('#') is var mark and > 0
            ? new SeriesPlace(series[..mark].Trim(' ', ','), decimal.TryParse(series[(mark + 1)..], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var position) ? position : null)
            : new SeriesPlace(series, null))
        .ToList();

    private static RequestPartState? Download(JsonElement item, BookFormat format)
    {
        var state = item.Text("trackedDownloadState");
        var stage = state?.ToLowerInvariant() switch
        {
            "downloadfailed" or "downloadfailedpending" or "importblocked" => RequestStage.NeedsAttention,
            "importpending" or "importing" => RequestStage.Importing,
            "imported" or "ignored" => (RequestStage?)null,
            null when string.Equals(item.Text("status"), "delay", StringComparison.OrdinalIgnoreCase) => RequestStage.Searching,
            _ => string.Equals(item.Text("trackedDownloadStatus"), "error", StringComparison.OrdinalIgnoreCase) ? RequestStage.NeedsAttention : RequestStage.Downloading,
        };
        if (stage == null) return null;
        var size = item.Decimal("size");
        var left = item.Decimal("sizeleft");
        return new RequestPartState
        {
            Format = format,
            Stage = stage.Value,
            Percent = stage == RequestStage.Downloading && size > 0 && left >= 0 ? (int)Math.Clamp((size.Value - left.Value) / size.Value * 100, 0, 100) : null,
            Message = stage == RequestStage.NeedsAttention && item.Text("errorMessage") is { } message ? RequestServerHttp.Shorten(message) : null,
        };
    }

    private static int Progress(RequestPartState state) => state.Stage switch
    {
        RequestStage.Importing => 3,
        RequestStage.Downloading => 2,
        RequestStage.NeedsAttention => 1,
        _ => 0,
    };

    private static RequestAnswer<RequestPartState> State(BookFormat format, RequestStage stage) =>
        RequestAnswer<RequestPartState>.Of(new RequestPartState { Format = format, Stage = stage });

    private static IReadOnlyList<BookFormat> FolderFormats(int? folderType) => folderType switch
    {
        1 => [BookFormat.Audiobook],
        2 => [BookFormat.EBook],
        _ => BothFormats,
    };

    private static string Scope(BookFormat format) => format == BookFormat.EBook ? "ebook" : "audiobook";

    private static BookFormat? FormatOf(JsonElement book) => book.Text("mediaType")?.ToLowerInvariant() switch
    {
        "ebook" => BookFormat.EBook,
        "audiobook" => BookFormat.Audiobook,
        _ => null,
    };

    private static bool IsLocal(JsonElement book) => book.Whole("id") > 0;
    private static bool HasFiles(JsonElement book) => book.Flag("hasFiles") == true || book.Child("statistics")?.Whole("bookFileCount") > 0;
    private static string? Author(JsonElement book) => book.Child("author")?.Text("authorName");

    private static string? Cover(JsonElement book) =>
        RequestServerJson.WebAddress(book.Text("remoteCover"))
        ?? book.Items("images").Select(image => RequestServerJson.WebAddress(image.Text("remoteUrl"))).FirstOrDefault(address => address != null);
}
