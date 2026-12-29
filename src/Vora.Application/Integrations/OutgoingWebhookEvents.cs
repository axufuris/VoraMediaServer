namespace Vora.Application.Integrations;

public static class OutgoingWebhookEvents
{
    public const string PlaybackStarted = "playback.started";
    public const string PlaybackPaused = "playback.paused";
    public const string PlaybackResumed = "playback.resumed";
    public const string PlaybackStopped = "playback.stopped";
    public const string MediaWatched = "media.watched";
    public const string ItemAdded = "library.item_added";
    public const string ScanFinished = "library.scan_finished";
    public const string RequestCreated = "request.created";
    public const string RequestApproved = "request.approved";
    public const string RequestAvailable = "request.available";
    public const string RecordingFinished = "recording.finished";
    public const string UpdateAvailable = "server.update_available";
    public const string SignInFailed = "auth.sign_in_failed";
    public const string Test = "test";

    public static readonly IReadOnlyList<OutgoingWebhookEventVM> All =
    [
        new(PlaybackStarted, "Playback started", "Someone starts a movie, an episode or a song.", "Playback"),
        new(PlaybackPaused, "Playback paused", "A video is paused.", "Playback"),
        new(PlaybackResumed, "Playback resumed", "A paused video plays again.", "Playback"),
        new(PlaybackStopped, "Playback stopped", "A video or song stops, with how far it got.", "Playback"),
        new(MediaWatched, "Title watched", "Someone plays a movie or an episode to the end, and it counts as watched.", "Playback"),
        new(ItemAdded, "Title added", "A new movie, show, season, episode or album is in a library. A library's first scan sends none.", "Library"),
        new(ScanFinished, "Library scan finished", "A full scan of a library is done.", "Library"),
        new(RequestCreated, "Request made", "Someone requests a movie or show.", "Requests"),
        new(RequestApproved, "Request approved", "A request is sent to Radarr or Sonarr, by an admin or by the approval rules.", "Requests"),
        new(RequestAvailable, "Request available", "A requested title arrives in a library.", "Requests"),
        new(RecordingFinished, "Recording finished", "A Live TV recording is saved and ready to watch.", "Live TV"),
        new(UpdateAvailable, "Update available", "A new Vora version is out: from the Windows update check, or on Docker from GitHub's latest release while a webhook wants this event.", "Server"),
        new(SignInFailed, "Sign-in failed", "Someone tries to sign in with a wrong email or password.", "Server")
    ];

    public static bool IsKnown(string eventName) => All.Any(e => e.Id == eventName);
}

public sealed record OutgoingWebhookEventVM(string Id, string Name, string Description, string Group);
