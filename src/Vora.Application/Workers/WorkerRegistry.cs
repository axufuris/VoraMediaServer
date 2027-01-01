using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vora.Application.Workers.ViewModels;
using Vora.Transcoding.Workers;

namespace Vora.Application.Workers;

public interface IWorkerRegistry
{
    WorkerRegistrationResult Register(string connectionId, WorkerRegistration registration, Action disconnect);

    bool Heartbeat(string connectionId, WorkerHeartbeat heartbeat);

    void Disconnected(string connectionId, Exception? error);

    IReadOnlyList<ConnectedWorker> RemoveSilentWorkers();

    IReadOnlyList<WorkerVM> List();

    IReadOnlyList<ConnectedWorker> Connected();

    bool IsConnected(string connectionId);

    string ServerVersion { get; }
}

public sealed record ConnectedWorker(
    Guid Id,
    string ConnectionId,
    string Name,
    string Version,
    IReadOnlyList<WorkerGpu> Gpus,
    IReadOnlyList<WorkerAccelerator> Accelerators,
    int MaxGpuTranscodes,
    int MaxCpuTranscodes,
    IReadOnlyList<string> PathMappings,
    DateTimeOffset ConnectedAt,
    DateTimeOffset LastHeartbeatAt,
    int RunningJobs,
    bool ListensToBooks = false);

public sealed class WorkerRegistry(string serverVersion, TimeProvider clock, ILogger<WorkerRegistry> logger) : IWorkerRegistry
{
    private const string Unknown = "unknown";

    private sealed record Entry(ConnectedWorker Worker, Action Disconnect);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public string ServerVersion => serverVersion;

    public WorkerRegistrationResult Register(string connectionId, WorkerRegistration registration, Action disconnect)
    {
        if (registration is null) return Refused(registration, WorkerRegistrationResult.Refuse("The worker sent no registration."));

        var versionRefusal = WorkerCompatibility.WhyRefused(TextOf(registration.Version), registration.ProtocolVersion, serverVersion);
        if (versionRefusal is not null) return Refused(registration, WorkerRegistrationResult.RefuseVersion(versionRefusal, serverVersion));

        var refusal = WhyRefused(registration);
        if (refusal is not null) return Refused(registration, WorkerRegistrationResult.Refuse(refusal));

        var now = clock.GetUtcNow();
        var worker = new ConnectedWorker(
            _entries.TryGetValue(connectionId, out var existing) ? existing.Worker.Id : Guid.NewGuid(),
            connectionId,
            registration.Name.Trim(),
            TextOf(registration.Version),
            ListOf(registration.Gpus),
            ListOf(registration.Accelerators),
            registration.MaxGpuTranscodes,
            registration.MaxCpuTranscodes,
            ListOf(registration.PathMappings),
            now,
            now,
            0,
            registration.ListensToBooks);
        _entries[connectionId] = new Entry(worker, disconnect);

        logger.LogInformation(
            "Transcode worker {Name} (version {Version}) joined: {Accelerators}; {MaxGpuTranscodes} GPU and {MaxCpuTranscodes} CPU transcode slots{Listening}.",
            worker.Name,
            worker.Version,
            WorkerAccelerator.Describe(worker.Accelerators),
            worker.MaxGpuTranscodes,
            worker.MaxCpuTranscodes,
            worker.ListensToBooks ? "; listens to audiobooks" : string.Empty);
        return WorkerRegistrationResult.Accept(worker.Id);
    }

    public bool Heartbeat(string connectionId, WorkerHeartbeat heartbeat)
    {
        while (_entries.TryGetValue(connectionId, out var entry))
        {
            var runningJobs = heartbeat is null ? 0 : Math.Max(0, heartbeat.RunningJobs);
            var beaten = entry with { Worker = entry.Worker with { LastHeartbeatAt = clock.GetUtcNow(), RunningJobs = runningJobs } };
            if (_entries.TryUpdate(connectionId, beaten, entry)) return true;
        }
        return false;
    }

    public void Disconnected(string connectionId, Exception? error)
    {
        if (!_entries.TryRemove(connectionId, out var entry)) return;

        if (error is null)
        {
            logger.LogInformation("Transcode worker {Name} left: it disconnected.", entry.Worker.Name);
        }
        else
        {
            logger.LogInformation("Transcode worker {Name} left: its connection was lost ({Error}).", entry.Worker.Name, error.Message);
        }
    }

    public IReadOnlyList<ConnectedWorker> RemoveSilentWorkers()
    {
        var now = clock.GetUtcNow();
        var cutoff = now - WorkerProtocol.HeartbeatTimeout;
        var gone = new List<ConnectedWorker>();
        foreach (var pair in _entries)
        {
            if (pair.Value.Worker.LastHeartbeatAt > cutoff) continue;
            if (!_entries.TryRemove(pair)) continue;

            logger.LogInformation(
                "Transcode worker {Name} left: no heartbeat for {Seconds:0} s, so the server closed its connection.",
                pair.Value.Worker.Name,
                (now - pair.Value.Worker.LastHeartbeatAt).TotalSeconds);
            pair.Value.Disconnect();
            gone.Add(pair.Value.Worker);
        }
        return gone;
    }

    public IReadOnlyList<WorkerVM> List() =>
        Connected().Select(ToVM).ToList();

    public IReadOnlyList<ConnectedWorker> Connected() =>
        _entries.Values
            .Select(entry => entry.Worker)
            .OrderBy(worker => worker.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(worker => worker.ConnectedAt)
            .ToList();

    public bool IsConnected(string connectionId) => _entries.ContainsKey(connectionId);

    private WorkerRegistrationResult Refused(WorkerRegistration? registration, WorkerRegistrationResult result)
    {
        logger.LogWarning("Refused transcode worker {Name}: {Reason}", NameOf(registration), result.Reason);
        return result;
    }

    private static string? WhyRefused(WorkerRegistration registration)
    {
        if (string.IsNullOrWhiteSpace(registration.Name)) return "The worker sent no name.";
        if (registration.MaxGpuTranscodes < 0 || registration.MaxCpuTranscodes < 0) return "The worker offered a negative number of transcode slots.";
        return null;
    }

    private static string NameOf(WorkerRegistration? registration) => TextOf(registration?.Name);

    private static string TextOf(string? value) => string.IsNullOrWhiteSpace(value) ? Unknown : value.Trim();

    private static IReadOnlyList<T> ListOf<T>(IReadOnlyList<T>? items) => items is null ? [] : [.. items];

    private static WorkerVM ToVM(ConnectedWorker worker) => new()
    {
        Id = worker.Id,
        Name = worker.Name,
        Version = worker.Version,
        Gpus = worker.Gpus.Select(gpu => new WorkerGpuVM { Id = gpu.Id, Name = gpu.Name, Vendor = gpu.Vendor }).ToList(),
        Accelerators = worker.Accelerators.Select(accelerator => new WorkerAcceleratorVM
        {
            Type = accelerator.Type,
            Device = accelerator.Device,
            Vendor = accelerator.Vendor,
            EncodesHdr = accelerator.EncodesHdr,
            HasVulkanInterop = accelerator.HasVulkanInterop
        }).ToList(),
        MaxGpuTranscodes = worker.MaxGpuTranscodes,
        MaxCpuTranscodes = worker.MaxCpuTranscodes,
        ListensToBooks = worker.ListensToBooks,
        RunningJobs = worker.RunningJobs,
        PathMappings = worker.PathMappings.ToList(),
        ConnectedAt = worker.ConnectedAt.UtcDateTime,
        LastHeartbeatAt = worker.LastHeartbeatAt.UtcDateTime
    };
}
