using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Application.FileSystem;
using Vora.Transcoding.Workers;

namespace Vora.Application.Workers;

public interface IWorkerJobListener
{
    void Started(JobStarted started);

    void Progressed(JobProgress progress);

    void Exited(JobExited exited);
}

public sealed record WorkerJobSpec(
    Guid JobId,
    ConnectedWorker Worker,
    WorkerSlot Slot,
    Guid MediaItemId,
    string TargetDirectory,
    string SourcePath,
    int FirstSegment,
    IWorkerJobListener Listener);

public enum SegmentReceipt
{
    Stored,
    UnknownJob,
    BadName,
    TooLarge,
    Failed
}

public interface IWorkerJobs
{
    string? Begin(WorkerJobSpec spec);

    bool End(Guid jobId);

    IReadOnlyList<WorkerLoad> Loads(Guid exceptMediaItemId);

    void Started(string connectionId, JobStarted message);

    void Progressed(string connectionId, JobProgress message);

    void Exited(string connectionId, JobExited message);

    void WorkerLeft(string connectionId, string reason);

    Task<SegmentReceipt> ReceiveSegmentAsync(Guid jobId, string? token, string fileName, Stream body, CancellationToken cancellationToken);

    string? SourceFor(Guid jobId, string? token);
}

public sealed class WorkerJobs(IWorkerRegistry registry, ILogger<WorkerJobs> logger) : IWorkerJobs
{
    private const int TokenBytes = 32;
    private const int CopyBufferBytes = 81920;
    private const string SegmentExtension = ".ts";

    private sealed class Job(WorkerJobSpec spec, byte[] tokenHash)
    {
        public WorkerJobSpec Spec { get; } = spec;

        public byte[] TokenHash { get; } = tokenHash;

        public Lock Gate { get; } = new();

        public bool Live { get; set; } = true;
    }

    private readonly Lock _gate = new();
    private readonly ConcurrentDictionary<Guid, Job> _jobs = new();

    internal long MaxSegmentBytes { get; init; } = WorkerProtocol.MaxSegmentBytes;

    public string? Begin(WorkerJobSpec spec)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(TokenBytes));
        lock (_gate)
        {
            if (!registry.IsConnected(spec.Worker.ConnectionId)) return null;
            _jobs[spec.JobId] = new Job(spec, Fingerprint(token));
        }
        return token;
    }

    public bool End(Guid jobId)
    {
        if (!_jobs.TryRemove(jobId, out var job)) return false;
        lock (job.Gate) job.Live = false;
        return true;
    }

    public IReadOnlyList<WorkerLoad> Loads(Guid exceptMediaItemId) =>
        _jobs.Values
            .Where(job => job.Spec.MediaItemId != exceptMediaItemId)
            .GroupBy(job => job.Spec.Worker.ConnectionId, StringComparer.Ordinal)
            .Select(group => new WorkerLoad(
                group.Key,
                group.Count(job => job.Spec.Slot == WorkerSlot.Gpu),
                group.Count(job => job.Spec.Slot == WorkerSlot.Cpu)))
            .ToList();

    public void Started(string connectionId, JobStarted message)
    {
        if (Owned(connectionId, message?.JobId) is { } job && message is not null) job.Spec.Listener.Started(message);
    }

    public void Progressed(string connectionId, JobProgress message)
    {
        if (Owned(connectionId, message?.JobId) is { } job && message is not null) job.Spec.Listener.Progressed(message);
    }

    public void Exited(string connectionId, JobExited message)
    {
        if (Owned(connectionId, message?.JobId) is not { } job || message is null || !End(job.Spec.JobId)) return;
        job.Spec.Listener.Exited(message);
    }

    public void WorkerLeft(string connectionId, string reason)
    {
        var left = new List<Job>();
        lock (_gate)
        {
            foreach (var job in _jobs.Values.Where(job => string.Equals(job.Spec.Worker.ConnectionId, connectionId, StringComparison.Ordinal)).ToList())
            {
                if (End(job.Spec.JobId)) left.Add(job);
            }
        }

        foreach (var job in left)
        {
            job.Spec.Listener.Exited(JobExited.HandBack(job.Spec.JobId, reason));
        }
    }

    public async Task<SegmentReceipt> ReceiveSegmentAsync(Guid jobId, string? token, string fileName, Stream body, CancellationToken cancellationToken)
    {
        if (Authorized(jobId, token) is not { } job) return SegmentReceipt.UnknownJob;
        if (SegmentIndex(job.Spec, fileName) is null) return SegmentReceipt.BadName;
        var target = SafePathResolver.ResolveContainedFilePath(job.Spec.TargetDirectory, fileName);
        if (target is null) return SegmentReceipt.BadName;

        var temporary = $"{target[..^SegmentExtension.Length]}.{jobId:N}{SegmentExtension}.tmp";
        try
        {
            if (!await CopyWithinLimitAsync(body, temporary, cancellationToken))
            {
                DeleteQuietly(temporary);
                return SegmentReceipt.TooLarge;
            }

            lock (job.Gate)
            {
                if (!job.Live)
                {
                    DeleteQuietly(temporary);
                    return SegmentReceipt.UnknownJob;
                }
                File.Move(temporary, target, overwrite: true);
            }
            return SegmentReceipt.Stored;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DeleteQuietly(temporary);
            logger.LogWarning("Could not store segment {FileName} from transcode worker {Worker}: {Reason}", fileName, job.Spec.Worker.Name, ex.Message);
            return SegmentReceipt.Failed;
        }
        catch (OperationCanceledException)
        {
            DeleteQuietly(temporary);
            throw;
        }
    }

    public string? SourceFor(Guid jobId, string? token) => Authorized(jobId, token)?.Spec.SourcePath;

    public static int? SegmentIndex(WorkerJobSpec spec, string fileName)
    {
        var prefix = $"{spec.MediaItemId}_";
        if (string.IsNullOrEmpty(fileName)
            || fileName.Length <= prefix.Length + SegmentExtension.Length
            || !fileName.StartsWith(prefix, StringComparison.Ordinal)
            || !fileName.EndsWith(SegmentExtension, StringComparison.Ordinal))
        {
            return null;
        }

        var number = fileName[prefix.Length..^SegmentExtension.Length];
        if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var index)) return null;
        if (!string.Equals(number, index.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)) return null;
        return index >= spec.FirstSegment ? index : null;
    }

    private Job? Owned(string connectionId, Guid? jobId) =>
        jobId is { } id && _jobs.TryGetValue(id, out var job) && string.Equals(job.Spec.Worker.ConnectionId, connectionId, StringComparison.Ordinal)
            ? job
            : null;

    private Job? Authorized(Guid jobId, string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || !_jobs.TryGetValue(jobId, out var job)) return null;
        return CryptographicOperations.FixedTimeEquals(Fingerprint(token.Trim()), job.TokenHash) ? job : null;
    }

    private async Task<bool> CopyWithinLimitAsync(Stream body, string path, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferBytes);
        try
        {
            await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferBytes, useAsync: true);
            long written = 0;
            int read;
            while ((read = await body.ReadAsync(buffer.AsMemory(0, CopyBufferBytes), cancellationToken)) > 0)
            {
                written += read;
                if (written > MaxSegmentBytes) return false;
                await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
            await file.FlushAsync(cancellationToken);
            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static byte[] Fingerprint(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
