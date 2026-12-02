using Microsoft.Extensions.DependencyInjection;
using Vora.Application.Settings;
using Vora.Domain.Enums;
using Vora.Transcoding.Workers;
using Vora.Worker.Connection;
using Vora.Worker.Jobs;

namespace Vora.Worker.Tests.Jobs;

public class JobWiringTests
{
    [Fact]
    public void The_host_gives_run_the_ffmpeg_jobs_and_an_upload_client_that_waits_for_large_segments()
    {
        using var host = WorkerHost.Build([]);

        host.Services.GetRequiredService<IJobProcesses>().Should().BeOfType<FfmpegJobProcesses>();
        using var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient(JobRunner.HttpClientName);
        client.Timeout.Should().Be(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void The_job_runner_offers_the_slots_and_gpus_the_worker_registered()
    {
        var settings = new RunSettings(new Uri("http://vora:8080/base/"), "token", "node-a", 3, 1, ["/media => /mnt/media"]);
        var accelerator = new WorkerAccelerator(HardwareAccelerationType.Vaapi, "/dev/dri/renderD128", GpuVendor.Amd, EncodesHdr: true, HasVulkanInterop: true);
        var registration = new WorkerRegistration("node-a", "1.4.0", WorkerProtocol.Version, [], [accelerator], 3, 1, settings.PathMappings);

        var runner = WorkerProgram.JobRunnerSettingsFor(settings, new WorkerSettings("/tmp/vora-worker"), registration);

        runner.MaxGpuTranscodes.Should().Be(3);
        runner.MaxCpuTranscodes.Should().Be(1);
        runner.TempDirectory.Should().Be("/tmp/vora-worker");
        runner.PathMappings.Should().Equal("/media => /mnt/media");
        runner.Accelerators.Should().Equal(new HardwareAccelerator(HardwareAccelerationType.Vaapi, "/dev/dri/renderD128", GpuVendor.Amd, HasVulkanInterop: true, EncodesHdr: true));
        runner.ServerAddress(WorkerProtocol.SourcePath(Guid.Empty)).Should().Be(new Uri("http://vora:8080/base/api/workers/jobs/00000000000000000000000000000000/source"));
    }
}
