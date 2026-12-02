namespace Vora.Transcoding.Workers;

public static class WorkerProtocol
{
    public const int Version = 1;
    public const string HubPath = "/hubs/workers";
    public const string RegisterMethod = "Register";
    public const string HeartbeatMethod = "Heartbeat";
    public const int MissedHeartbeats = 3;

    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(5);

    public static TimeSpan HeartbeatTimeout => HeartbeatInterval * MissedHeartbeats;
}
