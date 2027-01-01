namespace Vora.Application.Updates.ViewModels;

public sealed class ServerUpdateStatusVM
{
    public string CurrentVersion { get; set; } = string.Empty;
    public string? AvailableVersion { get; set; }
    public string? ReleasePage { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset? CheckedAt { get; set; }
    public string? CheckProblem { get; set; }
    public bool BundledDatabase { get; set; }
    public bool Updating { get; set; }
    public string? Stage { get; set; }
    public string? Failure { get; set; }
    public ServerUpdateAttemptVM? LastAttempt { get; set; }
    public string UpdateLogFolder { get; set; } = string.Empty;
    public AutomaticUpdateVM Automatic { get; set; } = new();
}

public sealed class AutomaticUpdateVM
{
    public bool Enabled { get; set; }
    public string WindowStart { get; set; } = "03:00";
    public string WindowEnd { get; set; } = "05:00";
    public string TimeZone { get; set; } = string.Empty;
    public AutomaticUpdateAttemptVM? LastAttempt { get; set; }
}

public enum AutomaticUpdateOutcome
{
    Installing,
    Installed,
    Failed
}

public sealed class AutomaticUpdateAttemptVM
{
    public string Version { get; set; } = string.Empty;
    public DateTimeOffset At { get; set; }
    public AutomaticUpdateOutcome Outcome { get; set; }
    public string? Failure { get; set; }
}

public sealed class AutomaticUpdateSettingsRequest
{
    public bool Enabled { get; set; }
    public string WindowStart { get; set; } = "03:00";
    public string WindowEnd { get; set; } = "05:00";
}

public sealed class ServerUpdateAttemptVM
{
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
    public DateTimeOffset At { get; set; }
    public bool Succeeded { get; set; }
}

public enum ServerUpdateOutcome
{
    Started,
    Busy,
    NoUpdate,
    AlreadyUpdating
}

public sealed class ApplyServerUpdateRequest
{
    public bool ConfirmBusy { get; set; }
}

public sealed class ServerUpdateApplyVM
{
    public ServerUpdateOutcome Outcome { get; set; }
    public int ActiveStreams { get; set; }
    public int LiveTvSessions { get; set; }
    public int Recordings { get; set; }
    public int RunningTasks { get; set; }
    public ServerUpdateStatusVM Status { get; set; } = new();
}
