using Vora.Application.Books;
using Vora.Application.Iptv;
using Vora.Application.Streaming;
using Vora.Application.Tasks;

namespace Vora.Application.Updates;

public sealed record ServerActivityCounts(int ActiveStreams, int LiveTvSessions, int Recordings, int RunningTasks, int RecordingsStarting, int Readers = 0)
{
    public bool Busy => ActiveStreams + LiveTvSessions + Recordings + RunningTasks + RecordingsStarting + Readers > 0;

    public string Describe()
    {
        var parts = new[]
        {
            Count(ActiveStreams, "stream playing", "streams playing"),
            Count(LiveTvSessions, "Live TV session", "Live TV sessions"),
            Count(Readers, "person reading or listening", "people reading or listening"),
            Count(Recordings, "recording in progress", "recordings in progress"),
            Count(RunningTasks, "task running", "tasks running"),
            Count(RecordingsStarting, "recording due to start", "recordings due to start")
        };
        var said = parts.Where(part => part is not null).ToList();
        return said.Count == 0 ? "nothing" : string.Join(", ", said);
    }

    private static string? Count(int count, string one, string many) => count switch
    {
        0 => null,
        1 => $"1 {one}",
        _ => $"{count} {many}"
    };
}

public interface IServerActivity
{
    Task<ServerActivityCounts> CountAsync(DateTime? recordingsStartingBeforeUtc);
    Task<bool> IsAnyonePlayingAsync();
}

public sealed class ServerActivity(
    IStreamRepository streams,
    IIptvRepository iptv,
    ITaskQueueManager tasks,
    ITimeshiftCoordinator live,
    IReadingStateRepository reading,
    TimeProvider clock) : IServerActivity
{
    public static readonly TimeSpan PlayingWithin = TimeSpan.FromMinutes(2);

    public async Task<ServerActivityCounts> CountAsync(DateTime? recordingsStartingBeforeUtc)
    {
        var activeStreams = (await streams.GetProjectedActiveStreamsAsync(PlayingWithin, session => session.Id)).Count();
        var recordings = await iptv.GetRecordingNowCountAsync();
        var runningTasks = tasks.GetAllTasks().Count(task => task is { Status: "Running" or "Cancelling", GoesOnAfterRestart: false });
        var starting = recordingsStartingBeforeUtc is { } before
            ? await iptv.GetRecordingsStartingBeforeCountAsync(clock.GetUtcNow().UtcDateTime, before)
            : 0;
        return new ServerActivityCounts(activeStreams, live.ActiveSessionCount, recordings, runningTasks, starting, await reading.CountReadersSinceAsync(clock.GetUtcNow().UtcDateTime - PlayingWithin));
    }

    public async Task<bool> IsAnyonePlayingAsync() =>
        live.ActiveSessionCount > 0 || (await streams.GetProjectedActiveStreamsAsync(PlayingWithin, session => session.Id)).Any();
}
