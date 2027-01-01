using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;
using Vora.Plugins.Providers.RequestServers;

namespace Vora.Plugins.Providers.Mylar;

public sealed class MylarRequestProvider : ReadingRequestProviderBase
{
    public const string PluginId = "mylar_requester";
    public const string MediaType = "Comic";
    private const string ServerName = "Mylar3";
    private static readonly TimeSpan BetweenLooks = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan LongestWaitForSeries = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan LongestWaitForSearch = TimeSpan.FromSeconds(20);

    private readonly IHttpClientFactory _clients;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;

    public MylarRequestProvider(IHttpClientFactory clients, ILogger<MylarRequestProvider> logger) : this(clients, logger, TimeProvider.System)
    {
    }

    internal MylarRequestProvider(IHttpClientFactory clients, ILogger<MylarRequestProvider> logger, TimeProvider time) : base(logger)
    {
        _clients = clients;
        _logger = logger;
        _time = time;
    }

    private sealed record Series(JsonElement Comic, IReadOnlyList<JsonElement> Issues)
    {
        public bool IsPaused => Is(Comic, "Paused");
        public bool IsReady => Issues.Count > 0 && !Is(Comic, "Loading");
    }

    public override string Id => PluginId;
    public override string Name => ServerName;
    public override string Description => "Sends comic requests to Mylar3, follows them, and reads the dates of the issues it is looking for.";
    public override string DocumentationUrl => "https://mylarcomics.com/";
    public override IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.Comic];
    public override string[] SupportedMediaTypes => [MediaType];
    public override int DefaultPort => 8090;

    public override async Task<PluginConnectionTestResult> TestConnectionAsync(RequestServerConnection server, CancellationToken cancellationToken = default)
    {
        var answer = await GetChoicesAsync(server, cancellationToken);
        return answer.Value == null ? PluginConnectionTestResult.Fail(answer.Message ?? string.Empty) : PluginConnectionTestResult.Ok($"Connected to {ServerName}");
    }

    public override async Task<RequestAnswer<RequestServerChoices>> GetChoicesAsync(RequestServerConnection server, CancellationToken cancellationToken = default)
    {
        var answer = await CallAsync(server, "getVersion", null, cancellationToken);
        if (answer.Value == null) return answer.Without<RequestServerChoices>();
        return answer.Value.Body.Child("data")?.Child("current_version") == null
            ? RequestAnswer<RequestServerChoices>.Failed(RequestProblem.UnexpectedAnswer, NotFromServer)
            : RequestAnswer<RequestServerChoices>.Of(new RequestServerChoices([], []));
    }

    public override async Task<RequestAnswer<IReadOnlyList<RequestTitle>>> FindTitlesAsync(RequestServerConnection server, string search, CancellationToken cancellationToken = default)
    {
        var words = search.Trim();
        if (words.Length == 0) return RequestAnswer<IReadOnlyList<RequestTitle>>.Of([]);
        var answer = await CallAsync(server, "findComic", $"name={Uri.EscapeDataString(words)}", cancellationToken);
        if (answer.Value == null) return answer.Without<IReadOnlyList<RequestTitle>>();
        if (answer.Value.Body.ValueKind != JsonValueKind.Array) return RequestAnswer<IReadOnlyList<RequestTitle>>.Failed(RequestProblem.UnexpectedAnswer, NotFromServer);
        return RequestAnswer<IReadOnlyList<RequestTitle>>.Of(answer.Value.Body.List()
            .Select(comic => (Id: ComicVineIds.Clean(comic.Text("comicid")), Comic: comic))
            .Where(found => found.Id != null && found.Comic.Text("name") != null)
            .DistinctBy(found => found.Id)
            .Select(found => new RequestTitle
            {
                Id = found.Id!,
                Title = found.Comic.Text("name")!,
                Year = found.Comic.Whole("comicyear") is > 0 and var year ? year : null,
                Publisher = found.Comic.Text("publisher"),
                Description = CatalogText.FromHtml(found.Comic.Text("description")),
                CoverUrl = RequestServerJson.WebAddress(found.Comic.Text("comicimage")) ?? RequestServerJson.WebAddress(found.Comic.Text("comicthumb")),
                IssueCount = found.Comic.Whole("issues"),
                IsOnServer = found.Comic.Child("haveit")?.ValueKind == JsonValueKind.Object,
            })
            .ToList());
    }

    public override async Task<RequestAnswer<IReadOnlyList<RequestIssue>>> GetIssuesAsync(RequestServerConnection server, string id, CancellationToken cancellationToken = default)
    {
        if (ComicVineIds.Clean(id) is not { } volumeId) return RequestAnswer<IReadOnlyList<RequestIssue>>.Failed(RequestProblem.NotFound, NoComicVineId);
        var found = await FindSeriesAsync(server, volumeId, cancellationToken);
        if (found.Value == null) return found.Without<IReadOnlyList<RequestIssue>>();
        if (!found.Value.IsReady) return RequestAnswer<IReadOnlyList<RequestIssue>>.Failed(RequestProblem.NotFound, StillReading);
        return RequestAnswer<IReadOnlyList<RequestIssue>>.Of(found.Value.Issues
            .Where(issue => issue.Text("number") != null)
            .Select(issue => new RequestIssue
            {
                Number = issue.Text("number") ?? string.Empty,
                Title = issue.Text("name"),
                Date = DateOf(issue, "releaseDate", "issueDate"),
                IsOnServer = StageOf(issue) == RequestStage.Available,
                IsWanted = StageOf(issue) is RequestStage.Searching or RequestStage.Downloading or RequestStage.NeedsAttention,
            })
            .ToList());
    }

    public override async Task<IReadOnlyList<RequestPartResult>> RequestAsync(RequestServerConnection server, ReadingRequest request, string settingsJson, CancellationToken cancellationToken = default)
    {
        var numbers = request.IssueNumbers.Distinct().ToList();
        if (ComicVineIds.Clean(request.Id) is not { } id) return Parts(numbers, RequestProblem.NotFound, NoComicVineId);

        var found = await ReadySeriesAsync(server, id, cancellationToken);
        if (found.Value is not { } series) return Parts(numbers, found.Problem, found.Message);
        if (series.IsPaused)
        {
            var woken = await CallAsync(server, "resumeComic", $"id={id}", cancellationToken);
            if (woken.Value == null) return Parts(numbers, woken.Problem, woken.Message);
        }

        if (numbers.Count > 0) return await RequestIssuesAsync(server, id, series, numbers, cancellationToken);
        if (series.Issues.All(issue => StageOf(issue) != RequestStage.NotRequested)) return Parts(numbers, RequestProblem.None, null);
        var wanted = await CallAsync(server, "changeStatus", $"id={id}&status_from=Skipped&status_to=Wanted", cancellationToken);
        return Parts(numbers, wanted.Problem, wanted.Message);
    }

    public override async Task<RequestAnswer<IReadOnlyList<RequestPartState>>> GetStateAsync(RequestServerConnection server, ReadingRequest request, CancellationToken cancellationToken = default)
    {
        var numbers = request.IssueNumbers.Distinct().ToList();
        if (ComicVineIds.Clean(request.Id) is not { } id) return NotRequested(numbers);
        var found = await FindSeriesAsync(server, id, cancellationToken);
        if (found.Problem == RequestProblem.NotFound) return NotRequested(numbers);
        if (found.Value is not { } series) return found.Without<IReadOnlyList<RequestPartState>>();
        return RequestAnswer<IReadOnlyList<RequestPartState>>.Of(numbers.Count == 0
            ? [RunState(series)]
            : numbers.Select(number => new RequestPartState { IssueNumber = number, Stage = FindIssue(series, number) is { } issue ? StageOf(issue) : RequestStage.NotRequested }).ToList());
    }

    public override async Task<RequestAnswer<IReadOnlyList<UpcomingRelease>>> GetUpcomingAsync(RequestServerConnection server, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var wanted = await CallAsync(server, "getWanted", null, cancellationToken);
        if (wanted.Value == null) return wanted.Without<IReadOnlyList<UpcomingRelease>>();
        var thisWeek = await CallAsync(server, "getUpcoming", "include_downloaded_issues=Y", cancellationToken);
        if (thisWeek.Value == null) _logger.LogWarning("{Server} didn't send this week's issues, so the release calendar leaves out the ones it already has: {Reason}", ServerName, thisWeek.Message);

        var releases = wanted.Value.Body.Items("issues").Select(issue => Release(issue, issue.Text("ComicName"), issue.Text("Issue_Number"), DateOf(issue, "ReleaseDate", "IssueDate")))
            .Concat((thisWeek.Value?.Body ?? default).List().Select(issue => Release(issue, issue.Text("DisplayComicName") ?? issue.Text("ComicName"), issue.Text("IssueNumber"), DateOf(issue, "IssueDate"))))
            .OfType<UpcomingRelease>()
            .Where(release => release.Date >= from && release.Date <= to)
            .GroupBy(release => release.Id, StringComparer.Ordinal)
            .Select(same => same.FirstOrDefault(release => release.IsOnServer) ?? same.First())
            .ToList();
        return RequestAnswer<IReadOnlyList<UpcomingRelease>>.Of(releases);
    }

    private static UpcomingRelease? Release(JsonElement issue, string? series, string? number, DateOnly? date) =>
        ComicVineIds.Clean(issue.Text("ComicID")) is { } seriesId && issue.Text("IssueID") is { } id && series != null && date is { } day
            ? new UpcomingRelease
            {
                Id = id,
                TitleId = seriesId,
                Title = number == null ? series : $"{series} #{number}",
                SubTitle = issue.Text("IssueName"),
                Date = day,
                IsOnServer = Is(issue, "Downloaded", "Status"),
            }
            : null;

    private async Task<RequestAnswer<Series>> ReadySeriesAsync(RequestServerConnection server, string id, CancellationToken cancellationToken)
    {
        var found = await FindSeriesAsync(server, id, cancellationToken);
        if (found.Value?.IsReady == true || found.Problem is not RequestProblem.None and not RequestProblem.NotFound) return found;
        if (found.Value == null)
        {
            var added = await CallAsync(server, "addComic", $"id={id}", cancellationToken);
            if (added.Value == null) return added.Without<Series>();
        }

        var until = _time.GetUtcNow() + LongestWaitForSeries;
        while (_time.GetUtcNow() < until)
        {
            await Task.Delay(BetweenLooks, _time, cancellationToken);
            found = await FindSeriesAsync(server, id, cancellationToken);
            if (found.Value?.IsReady == true) return found;
        }
        return RequestAnswer<Series>.Failed(RequestProblem.Busy, StillReading);
    }

    private async Task<IReadOnlyList<RequestPartResult>> RequestIssuesAsync(RequestServerConnection server, string id, Series series, IReadOnlyList<string> numbers, CancellationToken cancellationToken)
    {
        var failures = new Dictionary<string, (RequestProblem Problem, string? Message)>();
        foreach (var number in numbers)
        {
            if (FindIssue(series, number)?.Text("id") is not { } issueId) failures[number] = (RequestProblem.NotFound, $"{ServerName} doesn't list this issue yet.");
            else if (FindIssue(series, number) is { } issue && StageOf(issue) == RequestStage.NotRequested && await QueueIssueAsync(server, issueId, cancellationToken) is { } failure) failures[number] = failure;
        }

        var after = await FindSeriesAsync(server, id, cancellationToken);
        return numbers.Select(number =>
        {
            if (after.Value != null && FindIssue(after.Value, number) is { } issue && StageOf(issue) != RequestStage.NotRequested) return Part(number, RequestProblem.None, null);
            if (failures.TryGetValue(number, out var failure)) return Part(number, failure.Problem, failure.Message);
            return after.Value == null ? Part(number, after.Problem, after.Message) : Part(number, RequestProblem.Refused, $"{ServerName} didn't mark this issue as wanted.");
        }).ToList();
    }

    private async Task<(RequestProblem, string?)?> QueueIssueAsync(RequestServerConnection server, string issueId, CancellationToken cancellationToken)
    {
        using var patience = new CancellationTokenSource(LongestWaitForSearch, _time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, patience.Token);
        try
        {
            var answer = await CallAsync(server, "queueIssue", $"id={Uri.EscapeDataString(issueId)}", either.Token);
            return answer.Value == null ? (answer.Problem, answer.Message) : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (RequestProblem.Busy, $"{ServerName} took too long to answer.");
        }
    }

    private async Task<RequestAnswer<Series>> FindSeriesAsync(RequestServerConnection server, string id, CancellationToken cancellationToken)
    {
        var answer = await CallAsync(server, "getComic", $"id={id}", cancellationToken);
        if (answer.Value == null) return answer.Without<Series>();
        if (answer.Value.Body.Child("data") is not { } data) return RequestAnswer<Series>.Failed(RequestProblem.UnexpectedAnswer, NotFromServer);
        var comic = data.Items("comic").FirstOrDefault();
        return comic.ValueKind == JsonValueKind.Object
            ? RequestAnswer<Series>.Of(new Series(comic, data.Items("issues").ToList()))
            : RequestAnswer<Series>.Failed(RequestProblem.NotFound, $"{ServerName} doesn't have this series.");
    }

    private Task<RequestAnswer<RequestServerReply>> CallAsync(RequestServerConnection server, string command, string? query, CancellationToken cancellationToken)
    {
        var address = $"{server.BaseUrl}/api?apikey={Uri.EscapeDataString(server.ApiKey)}&cmd={command}{(query == null ? string.Empty : $"&{query}")}";
        return RequestServerHttp.SendAsync(_clients, ServerName, HttpMethod.Get, address, null, null, Judge, cancellationToken, readsText: true);
    }

    private static (RequestProblem, string)? Judge(HttpStatusCode status, JsonElement body)
    {
        if (body.Flag("success") != false) return null;
        var reason = body.Child("error")?.Text("message") ?? "it refused the request";
        return reason switch
        {
            "Incorrect API key" or "Missing API key" => (RequestProblem.KeyRefused, $"{ServerName} refused the API key."),
            "API not enabled" => (RequestProblem.NotSetUp, $"Turn on the API in {ServerName} under Settings, Web Interface."),
            _ when reason.Contains("not generated", StringComparison.OrdinalIgnoreCase) => (RequestProblem.NotSetUp, $"Generate an API key in {ServerName} under Settings, Web Interface."),
            _ => (RequestProblem.Refused, $"{ServerName}: {RequestServerHttp.Shorten(reason)}"),
        };
    }

    private static RequestPartState RunState(Series series)
    {
        if (!series.IsReady) return new RequestPartState { Stage = RequestStage.Requested };
        var followed = series.Issues.Select(StageOf).Where(stage => stage != RequestStage.NotRequested).ToList();
        var have = followed.Count(stage => stage == RequestStage.Available);
        var stage = followed.Count == 0 ? RequestStage.NotRequested
            : have == followed.Count ? RequestStage.Available
            : followed.Contains(RequestStage.Downloading) ? RequestStage.Downloading
            : followed.Contains(RequestStage.Searching) ? RequestStage.Searching
            : RequestStage.NeedsAttention;
        return new RequestPartState { Stage = stage, Have = have, Wanted = followed.Count };
    }

    private static RequestStage StageOf(JsonElement issue) => issue.Text("status")?.ToLowerInvariant() switch
    {
        "downloaded" or "archived" => RequestStage.Available,
        "snatched" => RequestStage.Downloading,
        "wanted" => RequestStage.Searching,
        "failed" => RequestStage.NeedsAttention,
        _ => RequestStage.NotRequested,
    };

    private static JsonElement? FindIssue(Series series, string number)
    {
        if (ComicMatcher.IssueNumber(number) is not { } wanted) return null;
        foreach (var issue in series.Issues)
            if (string.Equals(ComicMatcher.IssueNumber(issue.Text("number")), wanted, StringComparison.OrdinalIgnoreCase)) return issue;
        return null;
    }

    private static DateOnly? DateOf(JsonElement issue, params string[] names) => names.Select(name => issue.Date(name)).FirstOrDefault(date => date != null);

    private static bool Is(JsonElement element, string status, string name = "status") => string.Equals(element.Text(name), status, StringComparison.OrdinalIgnoreCase);

    private static RequestAnswer<IReadOnlyList<RequestPartState>> NotRequested(IReadOnlyList<string> numbers) =>
        RequestAnswer<IReadOnlyList<RequestPartState>>.Of(numbers.Count == 0
            ? [new RequestPartState { Stage = RequestStage.NotRequested }]
            : numbers.Select(number => new RequestPartState { IssueNumber = number, Stage = RequestStage.NotRequested }).ToList());

    private static IReadOnlyList<RequestPartResult> Parts(IReadOnlyList<string> numbers, RequestProblem problem, string? message) =>
        numbers.Count == 0 ? [Part(null, problem, message)] : numbers.Select(number => Part(number, problem, message)).ToList();

    private static RequestPartResult Part(string? number, RequestProblem problem, string? message) => new() { IssueNumber = number, Problem = problem, Message = message };

    private const string NoComicVineId = $"{ServerName} finds comics by their Comic Vine id, and this one has none.";
    private const string NotFromServer = $"The answer didn't come from {ServerName}. Check the address and URL base.";
    private const string StillReading = $"{ServerName} is still reading this series from Comic Vine. Send the request again in a few minutes.";
}
