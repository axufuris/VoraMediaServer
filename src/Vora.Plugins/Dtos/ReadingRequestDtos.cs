namespace Vora.Plugins.Dtos;

public sealed record RequestServerConnection(string BaseUrl, string ApiKey)
{
    public static RequestServerConnection To(string host, int port, bool useSsl, string urlBase, string apiKey)
    {
        var path = (urlBase ?? string.Empty).Trim().Trim('/');
        return new RequestServerConnection($"{(useSsl ? "https" : "http")}://{host.Trim()}{(port > 0 ? $":{port}" : string.Empty)}{(path.Length == 0 ? string.Empty : $"/{path}")}", apiKey.Trim());
    }

    public override string ToString() => BaseUrl;
}

public enum RequestProblem
{
    None,
    NotFound,
    Ambiguous,
    NotSetUp,
    Refused,
    KeyRefused,
    Busy,
    Unreachable,
    UnexpectedAnswer
}

public sealed record RequestAnswer<T> where T : class
{
    private RequestAnswer(T? value, RequestProblem problem, string? message)
    {
        Value = value;
        Problem = problem;
        Message = message;
    }

    public T? Value { get; }
    public RequestProblem Problem { get; }
    public string? Message { get; }

    public static RequestAnswer<T> Of(T value) => new(value, RequestProblem.None, null);
    public static RequestAnswer<T> Failed(RequestProblem problem, string message) => new(null, problem, message);
    public RequestAnswer<TOther> Without<TOther>() where TOther : class => RequestAnswer<TOther>.Failed(Problem, Message ?? string.Empty);
}

public sealed record RequestServerChoice(string Id, string Name, IReadOnlyList<BookFormat> Formats);

public sealed record RequestServerChoices(IReadOnlyList<RequestServerChoice> RootFolders, IReadOnlyList<RequestServerChoice> QualityProfiles);

public sealed record ServerBookFile(string Path, long? SizeBytes, IReadOnlyList<string> WorkIds);

public sealed record SeriesPlace(string Name, decimal? Position);

public sealed record RequestTitle
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? Creator { get; init; }
    public int? Year { get; init; }
    public string? Publisher { get; init; }
    public string? Description { get; init; }
    public string? CoverUrl { get; init; }
    public int? IssueCount { get; init; }
    public IReadOnlyList<SeriesPlace> Series { get; init; } = [];
    public IReadOnlyList<BookFormat> Formats { get; init; } = [];
    public IReadOnlyList<BookFormat> FormatsOnServer { get; init; } = [];
    public bool IsOnServer { get; init; }
}

public sealed record ReadingRequest
{
    public required string Id { get; init; }
    public IReadOnlyList<BookFormat> Formats { get; init; } = [];
    public bool OnlyTheseFormats { get; init; }
    public IReadOnlyList<string> IssueNumbers { get; init; } = [];
    public bool IsCollectedEdition { get; init; }
}

public sealed record RequestIssue
{
    public required string Number { get; init; }
    public string? Title { get; init; }
    public DateOnly? Date { get; init; }
    public bool IsOnServer { get; init; }
    public bool IsWanted { get; init; }
}

public sealed record RequestPartResult
{
    public BookFormat? Format { get; init; }
    public string? IssueNumber { get; init; }
    public RequestProblem Problem { get; init; }
    public string? Message { get; init; }
    public bool IsAccepted => Problem == RequestProblem.None;
}

public enum RequestStage
{
    NotRequested,
    Requested,
    Searching,
    Downloading,
    Importing,
    NeedsAttention,
    Available
}

public sealed record RequestPartState
{
    public BookFormat? Format { get; init; }
    public string? IssueNumber { get; init; }
    public RequestStage Stage { get; init; }
    public int? Percent { get; init; }
    public int? Have { get; init; }
    public int? Wanted { get; init; }
    public string? Message { get; init; }
}

public sealed record UpcomingRelease
{
    public required string Id { get; init; }
    public required string TitleId { get; init; }
    public required string Title { get; init; }
    public string? SubTitle { get; init; }
    public required DateOnly Date { get; init; }
    public BookFormat? Format { get; init; }
    public string? CoverUrl { get; init; }
    public IReadOnlyList<string> SeriesNames { get; init; } = [];
    public bool IsOnServer { get; init; }
}
