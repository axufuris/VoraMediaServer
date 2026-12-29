namespace Vora.Application.Integrations;

public static class ApiScopes
{
    public const string ActivityRead = "activity:read";
    public const string ActivityControl = "activity:control";
    public const string LibraryRead = "library:read";
    public const string LibraryScan = "library:scan";
    public const string RequestsRead = "requests:read";
    public const string RequestsWrite = "requests:write";
    public const string WatchedWrite = "watched:write";

    public static readonly IReadOnlyList<ApiScopeVM> All =
    [
        new(ActivityRead, "Read activity", "What is playing now and the watch history of every account.", true),
        new(ActivityControl, "Stop streams", "Stop a stream or send its viewer a message.", true),
        new(LibraryRead, "Read libraries", "Libraries, their titles, search, recently added, and the key's own profile's watched state and Continue Watching, as that profile sees them.", false),
        new(LibraryScan, "Scan libraries", "Start a scan of a library.", true),
        new(RequestsRead, "Read requests", "Every request and its status.", true),
        new(RequestsWrite, "Make requests", "Request a movie or show as the key's profile, under its account's approval rules.", false),
        new(WatchedWrite, "Mark watched", "Mark titles watched or unwatched for the key's own profile.", false)
    ];

    public static bool IsKnown(string scope) => All.Any(s => s.Id == scope);
}

public sealed record ApiScopeVM(string Id, string Name, string Description, bool ServerWide);
