using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Transcoding.Speech;
using Vora.Transcoding.Workers;

namespace Vora.Application.Workers;

public sealed record ListeningWork(string SoundPath, double LengthSeconds, string ModelPath, SpeechModelFile Model, string? Language);

public interface IWorkerListening
{
    bool CanListen { get; }

    Task<byte[]?> ListenAsync(ListeningWork work, CancellationToken cancellationToken);

    string? SoundFor(Guid jobId, string? token);

    string? ModelFor(Guid jobId, string? token);

    Task<SegmentReceipt> ReceiveWordsAsync(Guid jobId, string? token, Stream body, CancellationToken cancellationToken);

    void Failed(string connectionId, ListeningFailed message);

    void WorkerLeft(string connectionId, string reason);
}

public sealed class WorkerListening(IWorkerRegistry registry, IWorkerChannel? channel, TimeProvider clock, ILogger<WorkerListening> logger) : IWorkerListening
{
    private const int TokenBytes = 32;

    private static readonly TimeSpan TimeToFetchTheModel = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RestAfterFailing = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan StopWithin = TimeSpan.FromSeconds(5);

    private sealed record Answer(byte[]? Words, string? Reason);

    private sealed record Job(ConnectedWorker Worker, ListeningWork Work, byte[] TokenHash, TaskCompletionSource<Answer> Answered);

    private readonly ConcurrentDictionary<Guid, Job> _jobs = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _resting = new(StringComparer.Ordinal);

    public bool CanListen => channel is not null && registry.Connected().Any(worker => worker.ListensToBooks);

    public async Task<byte[]?> ListenAsync(ListeningWork work, CancellationToken cancellationToken)
    {
        if (channel is null || FreeWorker() is not { } worker) return null;

        var id = Guid.NewGuid();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(TokenBytes));
        var job = new Job(worker, work, Fingerprint(token), new TaskCompletionSource<Answer>(TaskCreationOptions.RunContinuationsAsynchronously));
        _jobs[id] = job;
        var finished = false;
        try
        {
            if (!registry.IsConnected(worker.ConnectionId)) return null;
            logger.LogInformation("Worker {Worker} listens to {Minutes:0} minutes of an audiobook.", worker.Name, work.LengthSeconds / 60);
            await channel.StartListeningAsync(worker.ConnectionId, new StartListening(id, work.Model, work.Language, work.LengthSeconds, token), cancellationToken);
            var answer = await job.Answered.Task.WaitAsync(SpeechTool.TimeLimit(work.LengthSeconds) + TimeToFetchTheModel, clock, cancellationToken);
            finished = true;
            if (answer.Words is { } words) return words;
            PassOver(worker, answer.Reason);
        }
        catch (TimeoutException)
        {
            PassOver(worker, "it took too long");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            PassOver(worker, ex.Message);
        }
        finally
        {
            _jobs.TryRemove(id, out _);
            if (!finished) await StopAsync(channel, worker, id);
        }
        return null;
    }

    public string? SoundFor(Guid jobId, string? token) => Authorized(jobId, token)?.Work.SoundPath;

    public string? ModelFor(Guid jobId, string? token) => Authorized(jobId, token)?.Work.ModelPath;

    public async Task<SegmentReceipt> ReceiveWordsAsync(Guid jobId, string? token, Stream body, CancellationToken cancellationToken)
    {
        if (Authorized(jobId, token) is not { } job) return SegmentReceipt.UnknownJob;

        using var words = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (words.Length + read > WorkerProtocol.MaxWordsBytes) return SegmentReceipt.TooLarge;
            words.Write(buffer, 0, read);
        }
        job.Answered.TrySetResult(new Answer(words.ToArray(), null));
        return SegmentReceipt.Stored;
    }

    public void Failed(string connectionId, ListeningFailed message)
    {
        if (message is null || !_jobs.TryGetValue(message.JobId, out var job) || job.Worker.ConnectionId != connectionId) return;
        job.Answered.TrySetResult(new Answer(null, message.Reason));
    }

    public void WorkerLeft(string connectionId, string reason)
    {
        _resting.TryRemove(connectionId, out _);
        foreach (var job in _jobs.Values.Where(job => job.Worker.ConnectionId == connectionId)) job.Answered.TrySetResult(new Answer(null, reason));
    }

    private ConnectedWorker? FreeWorker()
    {
        var now = clock.GetUtcNow();
        var busy = _jobs.Values.Select(job => job.Worker.ConnectionId).ToHashSet(StringComparer.Ordinal);
        return registry.Connected()
            .Where(worker => worker.ListensToBooks && !busy.Contains(worker.ConnectionId) && !(_resting.TryGetValue(worker.ConnectionId, out var until) && until > now))
            .MinBy(worker => worker.RunningJobs);
    }

    private void PassOver(ConnectedWorker worker, string? reason)
    {
        logger.LogWarning("Worker {Worker} couldn't listen to an audiobook: {Reason}", worker.Name, reason);
        if (registry.IsConnected(worker.ConnectionId)) _resting[worker.ConnectionId] = clock.GetUtcNow() + RestAfterFailing;
    }

    private async Task StopAsync(IWorkerChannel workers, ConnectedWorker worker, Guid jobId)
    {
        using var timeout = new CancellationTokenSource(StopWithin);
        try
        {
            await workers.StopJobAsync(worker.ConnectionId, jobId, timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogDebug("Could not tell worker {Worker} to stop listening: {Reason}", worker.Name, ex.Message);
        }
    }

    private Job? Authorized(Guid jobId, string? token) =>
        !string.IsNullOrWhiteSpace(token) && _jobs.TryGetValue(jobId, out var job) && CryptographicOperations.FixedTimeEquals(Fingerprint(token.Trim()), job.TokenHash) ? job : null;

    private static byte[] Fingerprint(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
