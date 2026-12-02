using Vora.Application.Settings;
using Vora.Application.Workers;
using Vora.Domain.Enums;
using Vora.Transcoding.Workers;

namespace Vora.Application.Tests.Workers;

public class WorkerPlacementTests
{
    private static readonly WorkerAccelerator Sdr = new(HardwareAccelerationType.QuickSync, "/dev/dri/renderD128", GpuVendor.Intel, EncodesHdr: false, HasVulkanInterop: false);
    private static readonly WorkerAccelerator Hdr = new(HardwareAccelerationType.Nvidia, "0", GpuVendor.Nvidia, EncodesHdr: true, HasVulkanInterop: false);

    private static ConnectedWorker Worker(string name, int maxGpu, int maxCpu, params WorkerAccelerator[] accelerators) => new(
        Guid.NewGuid(),
        "connection-" + name,
        name,
        "1.4.0",
        [],
        accelerators,
        maxGpu,
        maxCpu,
        [],
        DateTimeOffset.UtcNow,
        DateTimeOffset.UtcNow,
        0);

    private static PlacementRequest Gpu(bool keepsHdr = false, Guid? stayOn = null, params Guid[] avoid) => new(WorkerSlot.Gpu, keepsHdr, stayOn, avoid);

    private static PlacementRequest Cpu(Guid? stayOn = null) => new(WorkerSlot.Cpu, false, stayOn, []);

    private static WorkerLoad Load(ConnectedWorker worker, int gpu, int cpu) => new(worker.ConnectionId, gpu, cpu);

    [Fact]
    public void A_gpu_encode_goes_only_to_a_worker_whose_gpu_passed_and_has_a_free_gpu_slot()
    {
        var noGpu = Worker("node-a", 2, 2);
        var full = Worker("node-b", 1, 0, Sdr);
        var free = Worker("node-c", 2, 0, Sdr);

        WorkerPlacement.Choose([noGpu, full, free], [Load(full, 1, 0)], Gpu()).Should().Be(free);
        WorkerPlacement.Choose([noGpu, full], [Load(full, 1, 0)], Gpu()).Should().BeNull();
    }

    [Fact]
    public void Keeping_hdr_needs_a_gpu_that_passed_the_10_bit_hevc_test()
    {
        var sdrOnly = Worker("node-a", 2, 0, Sdr);
        var hdr = Worker("node-b", 2, 0, Hdr);

        WorkerPlacement.Choose([sdrOnly, hdr], [], Gpu(keepsHdr: true)).Should().Be(hdr);
        WorkerPlacement.Choose([sdrOnly], [], Gpu(keepsHdr: true)).Should().BeNull();
        WorkerPlacement.Choose([sdrOnly, hdr], [], Gpu()).Should().Be(sdrOnly, "with nothing to tell them apart the name decides");
    }

    [Fact]
    public void Cpu_only_work_goes_to_a_worker_offering_cpu_slots_whatever_its_gpus()
    {
        var gpuOnly = Worker("node-a", 2, 0, Hdr);
        var cpu = Worker("node-b", 0, 1);

        WorkerPlacement.Choose([gpuOnly, cpu], [], Cpu()).Should().Be(cpu);
        WorkerPlacement.Choose([gpuOnly, cpu], [Load(cpu, 0, 1)], Cpu()).Should().BeNull();
    }

    [Fact]
    public void The_least_loaded_worker_by_share_of_its_slots_wins()
    {
        var small = Worker("node-a", 2, 0, Sdr);
        var large = Worker("node-b", 4, 0, Sdr);

        WorkerPlacement.Choose([small, large], [Load(small, 1, 0), Load(large, 1, 0)], Gpu()).Should().Be(large, "1 of 4 is less loaded than 1 of 2");
        WorkerPlacement.Choose([small, large], [Load(large, 3, 0)], Gpu()).Should().Be(small);
    }

    [Fact]
    public void A_session_stays_on_its_worker_while_that_worker_has_room_even_when_another_is_emptier()
    {
        var current = Worker("node-b", 4, 0, Sdr);
        var emptier = Worker("node-a", 4, 0, Sdr);

        WorkerPlacement.Choose([emptier, current], [Load(current, 3, 0)], Gpu(stayOn: current.Id)).Should().Be(current);
        WorkerPlacement.Choose([emptier, current], [Load(current, 4, 0)], Gpu(stayOn: current.Id)).Should().Be(emptier, "a full worker can't keep it");
    }

    [Fact]
    public void A_worker_the_session_left_is_avoided()
    {
        var left = Worker("node-a", 2, 0, Sdr);
        var other = Worker("node-b", 2, 0, Sdr);

        WorkerPlacement.Choose([left, other], [], Gpu(avoid: left.Id)).Should().Be(other);
        WorkerPlacement.Choose([left], [], Gpu(avoid: left.Id)).Should().BeNull();
    }

    [Fact]
    public void Gpu_and_cpu_slots_are_counted_apart_on_each_worker()
    {
        var both = Worker("node-a", 1, 1, Sdr);

        WorkerPlacement.Choose([both], [Load(both, 1, 0)], Cpu()).Should().Be(both, "its GPU slot is taken, its CPU slot is not");
        WorkerPlacement.Choose([both], [Load(both, 0, 1)], Gpu()).Should().Be(both);
        WorkerPlacement.Choose([both], [Load(both, 1, 1)], Gpu()).Should().BeNull();
    }
}
