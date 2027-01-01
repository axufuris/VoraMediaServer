namespace Vora.Transcoding.Workers;

public static class WorkerProtocol
{
    public const int Version = 3;
    public const string HubPath = "/hubs/workers";
    public const string RegisterMethod = "Register";
    public const string HeartbeatMethod = "Heartbeat";
    public const string StartJobMethod = "StartJob";
    public const string PauseJobMethod = "PauseJob";
    public const string ResumeJobMethod = "ResumeJob";
    public const string StopJobMethod = "StopJob";
    public const string StartListeningMethod = "StartListening";
    public const string ListeningFailedMethod = "ListeningFailed";
    public const string JobStartedMethod = "JobStarted";
    public const string JobProgressMethod = "JobProgress";
    public const string JobExitedMethod = "JobExited";
    public const string JobsPath = "/api/workers/jobs";
    public const string ListeningPath = "/api/workers/listening";
    public const string JobTokenHeader = "X-Vora-Job-Token";
    public const string WorkerVersionHeader = "X-Vora-Worker-Version";
    public const string WorkerProtocolHeader = "X-Vora-Worker-Protocol";
    public const string ServerVersionHeader = "X-Vora-Server-Version";
    public const long MaxSegmentBytes = 1L << 30;
    public const long MaxWordsBytes = 64L << 20;
    public const int MissedHeartbeats = 3;

    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(5);

    public static TimeSpan HeartbeatTimeout => HeartbeatInterval * MissedHeartbeats;

    public static string SourcePath(Guid jobId) => $"{JobsPath}/{jobId:N}/source";

    public static string SoundPath(Guid jobId) => $"{ListeningPath}/{jobId:N}/sound";

    public static string ModelPath(Guid jobId) => $"{ListeningPath}/{jobId:N}/model";

    public static string WordsPath(Guid jobId) => $"{ListeningPath}/{jobId:N}/words";

    public static string SegmentPath(Guid jobId, string fileName) => $"{JobsPath}/{jobId:N}/segments/{Uri.EscapeDataString(fileName)}";
}
