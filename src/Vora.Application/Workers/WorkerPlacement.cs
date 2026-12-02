namespace Vora.Application.Workers;

public enum WorkerSlot
{
    Gpu,
    Cpu
}

public sealed record WorkerLoad(string ConnectionId, int GpuJobs, int CpuJobs)
{
    public int Jobs(WorkerSlot slot) => slot == WorkerSlot.Gpu ? GpuJobs : CpuJobs;
}

public sealed record PlacementRequest(WorkerSlot Slot, bool KeepsHdr, Guid? StayOn, IReadOnlyCollection<Guid> Avoid);

public static class WorkerPlacement
{
    public static ConnectedWorker? Choose(IReadOnlyList<ConnectedWorker> workers, IReadOnlyList<WorkerLoad> loads, PlacementRequest request)
    {
        var candidates = workers
            .Where(worker => !request.Avoid.Contains(worker.Id) && CanRun(worker, request))
            .Select(worker => (Worker: worker, Load: LoadOf(worker, loads)))
            .Where(candidate => candidate.Load.Jobs(request.Slot) < Slots(candidate.Worker, request.Slot))
            .ToList();

        if (request.StayOn is { } stayOn && candidates.FirstOrDefault(candidate => candidate.Worker.Id == stayOn).Worker is { } current)
        {
            return current;
        }

        return candidates
            .OrderBy(candidate => (double)candidate.Load.Jobs(request.Slot) / Slots(candidate.Worker, request.Slot))
            .ThenBy(candidate => candidate.Load.GpuJobs + candidate.Load.CpuJobs)
            .ThenBy(candidate => candidate.Worker.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(candidate => candidate.Worker.Id)
            .Select(candidate => candidate.Worker)
            .FirstOrDefault();
    }

    public static int Slots(ConnectedWorker worker, WorkerSlot slot) =>
        slot == WorkerSlot.Gpu ? Math.Max(0, worker.MaxGpuTranscodes) : Math.Max(0, worker.MaxCpuTranscodes);

    private static bool CanRun(ConnectedWorker worker, PlacementRequest request) =>
        request.Slot == WorkerSlot.Cpu
        || worker.Accelerators.Any(accelerator => !request.KeepsHdr || accelerator.EncodesHdr);

    private static WorkerLoad LoadOf(ConnectedWorker worker, IReadOnlyList<WorkerLoad> loads) =>
        loads.FirstOrDefault(load => string.Equals(load.ConnectionId, worker.ConnectionId, StringComparison.Ordinal))
        ?? new WorkerLoad(worker.ConnectionId, 0, 0);
}
