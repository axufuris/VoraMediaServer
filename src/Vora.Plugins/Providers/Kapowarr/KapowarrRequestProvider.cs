using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;
using Vora.Plugins.Providers.RequestServers;

namespace Vora.Plugins.Providers.Kapowarr;

public sealed class KapowarrRequestProvider : ReadingRequestProviderBase
{
    public const string PluginId = "kapowarr_requester";
    public const string MediaType = "Comic";
    private const string ServerName = "Kapowarr";
    private const int VolumesAtOnce = 4;
    private static readonly KapowarrReleases SharedReleases = new(TimeProvider.System);

    private readonly IHttpClientFactory _clients;
    private readonly ILogger _logger;
    private readonly KapowarrReleases _releases;

    public KapowarrRequestProvider(IHttpClientFactory clients, ILogger<KapowarrRequestProvider> logger) : this(clients, logger, SharedReleases)
    {
    }

    internal KapowarrRequestProvider(IHttpClientFactory clients, ILogger<KapowarrRequestProvider> logger, KapowarrReleases releases) : base(logger)
    {
        _clients = clients;
        _logger = logger;
        _releases = releases;
    }

    public override string Id => PluginId;
    public override string Name => ServerName;
    public override string Description => "Sends comic requests to Kapowarr, follows them, and reads the dates of the issues it is waiting for.";
    public override string DocumentationUrl => "https://casvt.github.io/Kapowarr/";
    public override IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.Comic];
    public override string[] SupportedMediaTypes => [MediaType];
    public override int DefaultPort => 5656;

    public override async Task<PluginConnectionTestResult> TestConnectionAsync(RequestServerConnection server, CancellationToken cancellationToken = default)
    {
        var answer = await GetAsync(server, "system/about", cancellationToken);
        return answer.Value == null
            ? PluginConnectionTestResult.Fail(answer.Message ?? string.Empty)
            : PluginConnectionTestResult.Ok($"Connected to {ServerName} {answer.Value.Body.Text("version")}".TrimEnd());
    }

    public override async Task<RequestAnswer<RequestServerChoices>> GetChoicesAsync(RequestServerConnection server, CancellationToken cancellationToken = default)
    {
        var folders = await GetAsync(server, "rootfolder", cancellationToken);
        return folders.Value == null
            ? folders.Without<RequestServerChoices>()
            : RequestAnswer<RequestServerChoices>.Of(new RequestServerChoices(Folders(folders.Value.Body), []));
    }

    public override async Task<RequestAnswer<IReadOnlyList<RequestTitle>>> FindTitlesAsync(RequestServerConnection server, string search, CancellationToken cancellationToken = default)
    {
        var words = search.Trim();
        if (words.Length == 0) return RequestAnswer<IReadOnlyList<RequestTitle>>.Of([]);
        var answer = await GetAsync(server, $"volumes/search?query={Uri.EscapeDataString(words)}", cancellationToken);
        return answer.Value == null
            ? answer.Without<IReadOnlyList<RequestTitle>>()
            : RequestAnswer<IReadOnlyList<RequestTitle>>.Of(answer.Value.Body.List()
                .Where(volume => volume.Text("comicvine_id") != null && volume.Text("title") != null)
                .Select(volume => new RequestTitle
                {
                    Id = volume.Text("comicvine_id")!,
                    Title = volume.Text("title")!,
                    Year = volume.Whole("year"),
                    Publisher = volume.Text("publisher"),
                    Description = CatalogText.FromHtml(volume.Text("description")),
                    CoverUrl = RequestServerJson.WebAddress(volume.Text("cover_link")),
                    IssueCount = volume.Whole("issue_count"),
                    IsOnServer = volume.Whole("already_added") > 0,
                })
                .ToList());
    }

    public override async Task<RequestAnswer<IReadOnlyList<RequestIssue>>> GetIssuesAsync(RequestServerConnection server, string id, CancellationToken cancellationToken = default)
    {
        if (ComicVineId(id) is not { } volumeId) return RequestAnswer<IReadOnlyList<RequestIssue>>.Failed(RequestProblem.NotFound, $"{ServerName} finds comics by their Comic Vine id, and this one has none.");
        var found = await FindVolumeAsync(server, volumeId, cancellationToken);
        if (found.Value == null) return found.Without<IReadOnlyList<RequestIssue>>();
        var isMonitored = found.Value.Body.Flag("monitored") == true;
        return RequestAnswer<IReadOnlyList<RequestIssue>>.Of(found.Value.Body.Items("issues")
            .Where(issue => issue.Text("issue_number") != null)
            .Select(issue => new RequestIssue
            {
                Number = issue.Text("issue_number") ?? string.Empty,
                Title = issue.Text("title"),
                Date = issue.Date("date"),
                IsOnServer = HasFile(issue),
                IsWanted = isMonitored && issue.Flag("monitored") == true,
            })
            .ToList());
    }

    public override async Task<IReadOnlyList<RequestPartResult>> RequestAsync(RequestServerConnection server, ReadingRequest request, string settingsJson, CancellationToken cancellationToken = default)
    {
        var settings = RequestServerJson.Settings(settingsJson);
        var searches = settings.Flag("searchOnAdd") ?? true;
        var keepsUp = !request.IsCollectedEdition && (settings.Flag("monitorNewIssues") ?? true);
        var issues = request.IssueNumbers.Distinct().ToList();
        if (ComicVineId(request.Id) is not { } id) return Parts(issues, RequestProblem.NotFound, $"{ServerName} finds comics by their Comic Vine id, and this one has none.");

        var found = await FindVolumeAsync(server, id, cancellationToken);
        if (found.Problem is not RequestProblem.None and not RequestProblem.NotFound) return Parts(issues, found.Problem, found.Message);
        var volume = found.Value;
        if (volume == null)
        {
            var folder = await RootFolderAsync(server, settings, cancellationToken);
            if (folder.Value == null) return Parts(issues, folder.Problem, folder.Message);
            var wasAlreadyThere = false;
            var added = await SendAsync(server, HttpMethod.Post, "volumes", new JsonObject
            {
                ["comicvine_id"] = int.Parse(id),
                ["root_folder_id"] = int.Parse(folder.Value.Id),
                ["monitor"] = true,
                ["monitoring_scheme"] = issues.Count > 0 ? "none" : "all",
                ["monitor_new_issues"] = issues.Count == 0 && keepsUp,
                ["auto_search"] = issues.Count == 0 && searches,
                ["special_version"] = "auto",
            }, (_, body) =>
            {
                wasAlreadyThere = body.Text("error") == "VolumeAlreadyAdded";
                return null;
            }, cancellationToken);
            if (added.Value != null)
                return issues.Count == 0 ? Parts(issues, RequestProblem.None, null) : await RequestIssuesAsync(server, added.Value.Body, issues, searches, cancellationToken);
            if (!wasAlreadyThere) return Parts(issues, added.Problem, added.Message);
            found = await FindVolumeAsync(server, id, cancellationToken);
            if (found.Value == null) return Parts(issues, found.Problem, found.Message);
            volume = found.Value;
        }

        if (issues.Count == 0) return Parts(issues, await RequestRunAsync(server, volume.Body, keepsUp, searches, cancellationToken));
        if (volume.Body.Flag("monitored") != true)
        {
            var woken = await SendAsync(server, HttpMethod.Put, $"volumes/{volume.Body.Whole("id")}", new JsonObject { ["monitored"] = true, ["monitor_new_issues"] = false, ["monitoring_scheme"] = "none" }, null, cancellationToken);
            if (woken.Value == null) return Parts(issues, woken.Problem, woken.Message);
        }
        return await RequestIssuesAsync(server, volume.Body, issues, searches, cancellationToken);
    }

    public override async Task<RequestAnswer<IReadOnlyList<RequestPartState>>> GetStateAsync(RequestServerConnection server, ReadingRequest request, CancellationToken cancellationToken = default)
    {
        var wanted = request.IssueNumbers.Distinct().ToList();
        if (ComicVineId(request.Id) is not { } id) return NotRequested(wanted);
        var found = await FindVolumeAsync(server, id, cancellationToken);
        if (found.Problem == RequestProblem.NotFound) return NotRequested(wanted);
        if (found.Value == null) return found.Without<IReadOnlyList<RequestPartState>>();
        var queue = await GetAsync(server, "activity/queue", cancellationToken);
        if (queue.Value == null) return queue.Without<IReadOnlyList<RequestPartState>>();

        var volume = found.Value.Body;
        var downloads = queue.Value.Body.List().Where(item => item.Whole("volume_id") == volume.Whole("id")).ToList();
        var issues = volume.Items("issues").ToList();
        if (wanted.Count == 0) return RequestAnswer<IReadOnlyList<RequestPartState>>.Of([RunState(volume, issues, downloads, _releases.Today)]);
        return RequestAnswer<IReadOnlyList<RequestPartState>>.Of(wanted.Select(number => IssueState(volume, issues, downloads, number)).ToList());
    }

    public override async Task<RequestAnswer<IReadOnlyList<UpcomingRelease>>> GetUpcomingAsync(RequestServerConnection server, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var all = await _releases.GetAsync(server, () => ReadReleasesAsync(server, cancellationToken), cancellationToken);
        return all.Value == null ? all : RequestAnswer<IReadOnlyList<UpcomingRelease>>.Of(all.Value.Where(release => release.Date >= from && release.Date <= to).ToList());
    }

    private async Task<(RequestAnswer<IReadOnlyList<UpcomingRelease>> Answer, bool IsComplete)> ReadReleasesAsync(RequestServerConnection server, CancellationToken cancellationToken)
    {
        var volumes = await GetAsync(server, "volumes?filter=monitored", cancellationToken);
        if (volumes.Value == null) return (volumes.Without<IReadOnlyList<UpcomingRelease>>(), false);
        var ids = volumes.Value.Body.List().Select(volume => volume.Whole("id")).OfType<int>().ToList();
        var answers = new RequestAnswer<RequestServerReply>?[ids.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, ids.Count), new ParallelOptions { MaxDegreeOfParallelism = VolumesAtOnce, CancellationToken = cancellationToken }, async (index, token) =>
            answers[index] = await GetAsync(server, $"volumes/{ids[index]}", token));
        var missed = answers.Where(answer => answer?.Value == null).ToList();
        if (ids.Count > 0 && missed.Count == ids.Count && missed[0] is { } failure) return (failure.Without<IReadOnlyList<UpcomingRelease>>(), false);
        if (missed.Count > 0) _logger.LogWarning("{Server} didn't answer for {Missed} of {Total} comic series, so the release calendar leaves them out for now", ServerName, missed.Count, ids.Count);
        return (RequestAnswer<IReadOnlyList<UpcomingRelease>>.Of(answers.Select(answer => answer?.Value).OfType<RequestServerReply>().SelectMany(reply => Releases(reply.Body)).ToList()), missed.Count == 0);
    }

    private static IEnumerable<UpcomingRelease> Releases(JsonElement volume)
    {
        if (volume.Text("comicvine_id") is not { } volumeId || volume.Text("title") is not { } title) yield break;
        foreach (var issue in volume.Items("issues"))
        {
            var hasFile = HasFile(issue);
            if (!hasFile && issue.Flag("monitored") != true) continue;
            if (issue.Text("comicvine_id") is not { } id || issue.Date("date") is not { } date) continue;
            yield return new UpcomingRelease
            {
                Id = id,
                TitleId = volumeId,
                Title = issue.Text("issue_number") is { } number ? $"{title} #{number}" : title,
                SubTitle = issue.Text("title"),
                Date = date,
                IsOnServer = hasFile,
            };
        }
    }

    private async Task<RequestAnswer<RequestServerReply>> FindVolumeAsync(RequestServerConnection server, string id, CancellationToken cancellationToken)
    {
        var volumes = await GetAsync(server, $"volumes?query={Uri.EscapeDataString($"cv:{id}")}", cancellationToken);
        if (volumes.Value == null) return volumes;
        var local = volumes.Value.Body.List().Where(volume => volume.Text("comicvine_id") == id).Select(volume => volume.Whole("id")).FirstOrDefault(volume => volume > 0);
        return local == null
            ? RequestAnswer<RequestServerReply>.Failed(RequestProblem.NotFound, $"{ServerName} doesn't have this series.")
            : await GetAsync(server, $"volumes/{local}", cancellationToken);
    }

    private async Task<RequestAnswer<RequestServerChoice>> RootFolderAsync(RequestServerConnection server, JsonElement settings, CancellationToken cancellationToken)
    {
        var choices = await GetChoicesAsync(server, cancellationToken);
        if (choices.Value == null) return choices.Without<RequestServerChoice>();
        var folders = choices.Value.RootFolders;
        var chosen = settings.Text("rootFolderId");
        var folder = chosen == null ? (folders.Count == 1 ? folders[0] : null) : folders.FirstOrDefault(choice => choice.Id == chosen);
        return folder == null
            ? RequestAnswer<RequestServerChoice>.Failed(RequestProblem.NotSetUp, folders.Count == 0 ? $"{ServerName} has no root folder yet." : $"Choose {ServerName}'s root folder in the request server's settings.")
            : RequestAnswer<RequestServerChoice>.Of(folder);
    }

    private async Task<(RequestProblem Problem, string? Message)> RequestRunAsync(RequestServerConnection server, JsonElement volume, bool keepsUp, bool searches, CancellationToken cancellationToken)
    {
        var id = volume.Whole("id");
        var missing = volume.Items("issues").Where(issue => !HasFile(issue)).ToList();
        var change = new JsonObject();
        if (volume.Flag("monitored") != true) change["monitored"] = true;
        if (keepsUp && volume.Flag("monitor_new_issues") != true) change["monitor_new_issues"] = true;
        if (missing.Any(issue => issue.Flag("monitored") != true)) change["monitoring_scheme"] = "all";
        if (change.Count == 0) return (RequestProblem.None, null);
        var changed = await SendAsync(server, HttpMethod.Put, $"volumes/{id}", change, null, cancellationToken);
        if (changed.Value == null) return (changed.Problem, changed.Message);
        if (searches && missing.Count > 0) await SearchAsync(server, new JsonObject { ["cmd"] = "auto_search", ["volume_id"] = id }, cancellationToken);
        return (RequestProblem.None, null);
    }

    private async Task<IReadOnlyList<RequestPartResult>> RequestIssuesAsync(RequestServerConnection server, JsonElement volume, IReadOnlyList<string> wanted, bool searches, CancellationToken cancellationToken)
    {
        var issues = volume.Items("issues").ToList();
        var results = new List<RequestPartResult>();
        foreach (var number in wanted)
        {
            if (FindIssue(issues, number) is not { } issue)
            {
                results.Add(Part(number, RequestProblem.NotFound, $"{ServerName} doesn't list this issue yet."));
                continue;
            }
            if (HasFile(issue))
            {
                results.Add(Part(number, RequestProblem.None, null));
                continue;
            }
            var id = issue.Whole("id");
            var changed = await SendAsync(server, HttpMethod.Put, $"issues/{id}", new JsonObject { ["monitored"] = true }, null, cancellationToken);
            if (changed.Value != null && searches)
                await SearchAsync(server, new JsonObject { ["cmd"] = "auto_search_issue", ["volume_id"] = volume.Whole("id"), ["issue_id"] = id }, cancellationToken);
            results.Add(Part(number, changed.Problem, changed.Message));
        }
        return results;
    }

    private async Task SearchAsync(RequestServerConnection server, JsonObject task, CancellationToken cancellationToken)
    {
        var answer = await SendAsync(server, HttpMethod.Post, "system/tasks", task, null, cancellationToken);
        if (answer.Value == null) _logger.LogWarning("{Server} took the request but didn't start a search: {Reason}", ServerName, answer.Message);
    }

    private Task<RequestAnswer<RequestServerReply>> GetAsync(RequestServerConnection server, string path, CancellationToken cancellationToken) =>
        SendAsync(server, HttpMethod.Get, path, null, null, cancellationToken);

    private async Task<RequestAnswer<RequestServerReply>> SendAsync(RequestServerConnection server, HttpMethod method, string path, JsonNode? body, Func<HttpStatusCode, JsonElement, (RequestProblem, string)?>? judge, CancellationToken cancellationToken)
    {
        var address = $"{server.BaseUrl}/api/{path}{(path.Contains('?') ? '&' : '?')}api_key={Uri.EscapeDataString(server.ApiKey)}";
        var answer = await RequestServerHttp.SendAsync(_clients, ServerName, method, address, null, body, (status, json) => judge?.Invoke(status, json) ?? Judge(status, json), cancellationToken);
        return answer.Value == null ? answer : RequestAnswer<RequestServerReply>.Of(answer.Value with { Body = answer.Value.Body.Child("result") ?? default });
    }

    private static (RequestProblem, string)? Judge(HttpStatusCode status, JsonElement body)
    {
        if ((int)status == 509) return (RequestProblem.Busy, $"Comic Vine told {ServerName} to wait. Try again later.");
        if ((int)status < 300)
            return body.ValueKind == JsonValueKind.Object && body.TryGetProperty("result", out _) ? null : (RequestProblem.UnexpectedAnswer, $"The answer didn't come from {ServerName}. Check the address and URL base.");
        return body.Text("error") switch
        {
            "InvalidKeyValue" when body.Child("result")?.Text("key") == "comicvine_api_key" => (RequestProblem.NotSetUp, $"{ServerName}'s own Comic Vine API key is missing or wrong. Set it in {ServerName}."),
            "VolumeNotMatched" => (RequestProblem.NotFound, $"{ServerName} can't find this series on Comic Vine."),
            "RootFolderNotFound" => (RequestProblem.NotSetUp, $"{ServerName} no longer has the chosen root folder."),
            _ => null,
        };
    }

    private static RequestPartState RunState(JsonElement volume, IReadOnlyList<JsonElement> issues, IReadOnlyList<JsonElement> downloads, DateOnly today)
    {
        var isMonitored = volume.Flag("monitored") == true;
        var followed = issues.Where(issue => HasFile(issue) || issue.Flag("monitored") == true).ToList();
        var wanted = followed.Where(issue => HasFile(issue) || !(issue.Date("date") > today)).ToList();
        var have = wanted.Count(HasFile);
        var state = Downloading(downloads) ?? new RequestPartState
        {
            Stage = wanted.Count > 0 && have == wanted.Count ? RequestStage.Available
                : isMonitored && followed.Count > 0 ? RequestStage.Searching
                : RequestStage.NotRequested,
        };
        return state with { Have = have, Wanted = wanted.Count };
    }

    private static RequestPartState IssueState(JsonElement volume, IReadOnlyList<JsonElement> issues, IReadOnlyList<JsonElement> downloads, string number)
    {
        if (FindIssue(issues, number) is not { } issue) return new RequestPartState { IssueNumber = number, Stage = RequestStage.NotRequested };
        if (HasFile(issue)) return new RequestPartState { IssueNumber = number, Stage = RequestStage.Available };
        var state = Downloading(downloads.Where(item => item.Whole("issue_id") == issue.Whole("id")).ToList())
            ?? new RequestPartState { Stage = volume.Flag("monitored") == true && issue.Flag("monitored") == true ? RequestStage.Searching : RequestStage.NotRequested };
        return state with { IssueNumber = number };
    }

    private static RequestPartState? Downloading(IReadOnlyList<JsonElement> downloads)
    {
        var active = downloads.Where(item => item.Text("status") is "queued" or "paused" or "downloading" or "seeding" or "importing" or "shutting down").ToList();
        if (active.Count == 0) return null;
        if (active.All(item => item.Text("status") == "importing")) return new RequestPartState { Stage = RequestStage.Importing };
        var sized = active.Where(item => item.Decimal("size") > 0).ToList();
        return new RequestPartState { Stage = RequestStage.Downloading, Percent = sized.Count == 0 ? null : (int)Math.Clamp(sized.Average(item => item.Decimal("progress") ?? 0), 0, 100) };
    }

    private static RequestAnswer<IReadOnlyList<RequestPartState>> NotRequested(IReadOnlyList<string> issues) =>
        RequestAnswer<IReadOnlyList<RequestPartState>>.Of(issues.Count == 0
            ? [new RequestPartState { Stage = RequestStage.NotRequested }]
            : issues.Select(number => new RequestPartState { IssueNumber = number, Stage = RequestStage.NotRequested }).ToList());

    private static IReadOnlyList<RequestPartResult> Parts(IReadOnlyList<string> issues, (RequestProblem Problem, string? Message) outcome) => Parts(issues, outcome.Problem, outcome.Message);

    private static IReadOnlyList<RequestPartResult> Parts(IReadOnlyList<string> issues, RequestProblem problem, string? message) =>
        issues.Count == 0 ? [Part(null, problem, message)] : issues.Select(id => Part(id, problem, message)).ToList();

    private static RequestPartResult Part(string? number, RequestProblem problem, string? message) => new() { IssueNumber = number, Problem = problem, Message = message };

    private static List<RequestServerChoice> Folders(JsonElement folders) =>
        folders.List()
            .Where(folder => folder.Whole("id") > 0)
            .Select(folder => new RequestServerChoice(folder.Text("id")!, folder.Text("folder") ?? folder.Text("id")!, []))
            .ToList();

    private static JsonElement? FindIssue(IReadOnlyList<JsonElement> issues, string number)
    {
        var wanted = ComicMatcher.IssueNumber(number);
        foreach (var issue in issues)
            if (wanted != null && string.Equals(ComicMatcher.IssueNumber(issue.Text("issue_number")), wanted, StringComparison.OrdinalIgnoreCase)) return issue;
        return null;
    }

    private static bool HasFile(JsonElement issue) => issue.Items("files").Any();

    private static string? ComicVineId(string? id)
    {
        var text = id?.Trim();
        if (text != null && text.StartsWith("cv:", StringComparison.OrdinalIgnoreCase)) text = text[3..];
        return ComicIds.Clean(text) is { } digits && int.TryParse(digits, out var number) && number > 0 ? number.ToString() : null;
    }
}
