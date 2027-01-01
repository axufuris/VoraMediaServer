using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Settings;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;
using Vora.Transcoding.Workers;
using Vora.Worker.Jobs;

namespace Vora.Worker.Tests.Jobs;

public sealed class JobRunnerTests : IDisposable
{
    private const string Token = "0123456789ABCDEF0123456789ABCDEF";
    private static readonly Uri ServerUrl = new("http://server.test/vora/");
    private static readonly HardwareAccelerator Sdr = new(HardwareAccelerationType.QuickSync, "/dev/dri/renderD128", GpuVendor.Intel);
    private static readonly HardwareAccelerator Hdr = new(HardwareAccelerationType.Nvidia, "0", GpuVendor.Nvidia, EncodesHdr: true);
    private static readonly JobTimings Fast = new(
        TimeSpan.FromMilliseconds(20),
        TimeSpan.FromMilliseconds(10),
        3,
        TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(3));

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-job-runner-" + Guid.NewGuid().ToString("N"));
    private readonly EventLog _log = new();
    private readonly SegmentServer _server;
    private readonly RecordingReports _reports;

    public JobRunnerTests()
    {
        Directory.CreateDirectory(_root);
        _server = new SegmentServer(_log);
        _reports = new RecordingReports(_log);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private JobRunner Runner(ScriptedProcesses processes, int maxGpu = 2, int maxCpu = 1, IReadOnlyList<HardwareAccelerator>? accelerators = null, IReadOnlyList<string>? mappings = null) =>
        new(
            new JobRunnerSettings(ServerUrl, mappings ?? [], maxGpu, maxCpu, Path.Combine(_root, "temp"), accelerators ?? [Sdr]),
            processes,
            () => new HttpClient(_server, disposeHandler: false),
            Fast,
            NullLogger<JobRunner>.Instance,
            new NoSpeech());

    private string SourceFile(string name = "movie.mkv", int size = 16)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    private static StartJob Job(
        string sourcePath,
        long size,
        JobHardware hardware = JobHardware.GpuEncode,
        Guid? mediaItemId = null,
        int startSegment = 0,
        bool keyframes = false,
        PlaybackDecisionVM? decision = null)
    {
        var key = mediaItemId ?? Guid.NewGuid();
        var jobId = Guid.NewGuid();
        return new StartJob(
            jobId,
            7,
            key,
            decision ?? new PlaybackDecisionVM { MediaItemId = key, Decision = StreamingState.Transcode, VideoStrategy = "Transcode", TargetVideoCodec = VideoCodec.H264 },
            new TranscodeOptions(),
            keyframes ? new SegmentLaunch(startSegment, 0, 0, [4.1, 8.2]) : SegmentLaunch.Uniform(startSegment),
            keyframes ? $"{key}_%d.part" : $"{key}_%d.ts",
            keyframes ? $"_ffmpeg_{key}.list" : $"_ffmpeg_{key}.m3u8",
            new JobInput(sourcePath, size, WorkerProtocol.SourcePath(jobId)),
            hardware,
            Token);
    }

    private async Task<JobExited> ExitOfAsync(Guid jobId)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            if (_reports.Of<JobExited>().FirstOrDefault(exited => exited.JobId == jobId) is { } exited) return exited;
            await Task.Delay(10, Ct);
        }
        throw new TimeoutException($"Job {jobId} never reported its exit.");
    }

    private static async Task EventuallyAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Waited 15 s for {what}.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Every_finished_segment_is_uploaded_once_in_order_with_the_token_before_the_exit_is_reported()
    {
        var source = SourceFile();
        var processes = new ScriptedProcesses(_ => new Script(Segments: 5));
        var runner = Runner(processes);
        var job = Job(source, 16, startSegment: 3);

        runner.Accept(job, _reports);
        var exited = await ExitOfAsync(job.JobId);

        exited.Should().Be(new JobExited(job.JobId, 0, string.Empty, false, false));
        var names = Enumerable.Range(3, 5).Select(segment => $"{job.MediaItemId}_{segment}.ts").ToList();
        _log.Entries.Should().Equal(new[] { "started" }.Concat(names.Select(name => "put " + name)).Append("exited"));
        _server.Uploads.Select(upload => upload.Path).Should().Equal(names.Select(name => $"/vora/api/workers/jobs/{job.JobId:N}/segments/{name}"));
        _server.Uploads.Should().OnlyContain(upload => upload.Token == Token);
        _server.Uploads.Select(upload => upload.Body[0]).Should().Equal(3, 4, 5, 6, 7);
        Directory.Exists(Path.Combine(_root, "temp", "jobs", job.JobId.ToString("N"))).Should().BeFalse();
        runner.RunningJobs.Should().Be(0);
    }

    [Fact]
    public async Task Copied_video_uploads_only_what_ffmpeg_listed_as_finished()
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 3));
        var runner = Runner(processes);
        var job = Job(SourceFile(), 16, JobHardware.Cpu, keyframes: true);

        runner.Accept(job, _reports);
        (await ExitOfAsync(job.JobId)).ExitCode.Should().Be(0);

        _log.Entries.Should().Equal("started", $"put {job.MediaItemId}_0.ts", $"put {job.MediaItemId}_1.ts", $"put {job.MediaItemId}_2.ts", "exited");
    }

    [Fact]
    public async Task A_failed_ffmpeg_still_uploads_what_it_finished_then_reports_its_code_and_stderr()
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 2, ExitCode: 1, Stderr: "line 1\nCannot load nvcuda.dll\n"));
        var runner = Runner(processes);
        var job = Job(SourceFile(), 16);

        runner.Accept(job, _reports);
        var exited = await ExitOfAsync(job.JobId);

        exited.ExitCode.Should().Be(1);
        exited.StderrTail.Should().Be("line 1\nCannot load nvcuda.dll");
        exited.HandedBack.Should().BeFalse();
        _log.Entries.Should().Equal("started", $"put {job.MediaItemId}_0.ts", $"put {job.MediaItemId}_1.ts", "exited");
    }

    [Fact]
    public async Task Segments_the_server_will_not_take_turn_a_clean_exit_into_a_hand_back()
    {
        _server.Answer = _ => HttpStatusCode.ServiceUnavailable;
        var runner = Runner(new ScriptedProcesses(_ => new Script(Segments: 2)));
        var job = Job(SourceFile(), 16);

        runner.Accept(job, _reports);
        var exited = await ExitOfAsync(job.JobId);

        exited.HandedBack.Should().BeTrue("the server would otherwise record the wrong end of the file");
        exited.StderrTail.Should().Contain("could not be uploaded");
    }

    [Fact]
    public async Task A_job_the_server_has_forgotten_stops()
    {
        _server.Answer = _ => HttpStatusCode.NotFound;
        var processes = new ScriptedProcesses(_ => new Script(Segments: 1, RunsUntilStopped: true));
        var runner = Runner(processes);
        var job = Job(SourceFile(), 16);

        runner.Accept(job, _reports);
        var exited = await ExitOfAsync(job.JobId);

        exited.Stopped.Should().BeTrue();
        processes.Runs.Single().WasStopped.Should().BeTrue();
    }

    [Fact]
    public async Task Jobs_beyond_the_workers_slots_are_handed_back_at_once_and_gpu_and_cpu_slots_are_apart()
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 1, RunsUntilStopped: true));
        var runner = Runner(processes, maxGpu: 1, maxCpu: 1);
        var source = SourceFile();
        var first = Job(source, 16);
        var second = Job(source, 16);
        var cpu = Job(source, 16, JobHardware.Cpu);
        var secondCpu = Job(source, 16, JobHardware.GpuDecode);

        runner.Accept(first, _reports);
        runner.Accept(second, _reports);
        runner.Accept(cpu, _reports);
        runner.Accept(secondCpu, _reports);

        (await ExitOfAsync(second.JobId)).Should().Be(JobExited.HandBack(second.JobId, "no free GPU slot (1 of 1 in use)"));
        (await ExitOfAsync(secondCpu.JobId)).Should().Be(JobExited.HandBack(secondCpu.JobId, "no free CPU slot (1 of 1 in use)"));
        runner.RunningJobs.Should().Be(2);

        runner.Stop(first.JobId);
        runner.Stop(cpu.JobId);
        (await ExitOfAsync(first.JobId)).Stopped.Should().BeTrue();
        (await ExitOfAsync(cpu.JobId)).Stopped.Should().BeTrue();
    }

    [Fact]
    public async Task A_new_launch_of_the_same_media_item_replaces_the_old_one_even_with_every_slot_taken()
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 1, RunsUntilStopped: true));
        var runner = Runner(processes, maxGpu: 1);
        var source = SourceFile();
        var mediaItemId = Guid.NewGuid();
        var before = Job(source, 16, mediaItemId: mediaItemId);
        var seek = Job(source, 16, mediaItemId: mediaItemId, startSegment: 40);

        runner.Accept(before, _reports);
        await EventuallyAsync(() => processes.Runs.Count == 1, "the first launch");
        runner.Accept(seek, _reports);

        (await ExitOfAsync(before.JobId)).Stopped.Should().BeTrue();
        await EventuallyAsync(() => processes.Runs.Count == 2, "the seek's launch");
        processes.Runs[1].Job.Launch.StartSegment.Should().Be(40);
        runner.JobIds.Should().Equal(seek.JobId);

        runner.Stop(seek.JobId);
        await ExitOfAsync(seek.JobId);
    }

    [Fact]
    public async Task A_job_sent_twice_runs_once_and_is_never_reported_as_handed_back()
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 1, RunsUntilStopped: true));
        var runner = Runner(processes, maxGpu: 1);
        var job = Job(SourceFile(), 16);

        runner.Accept(job, _reports);
        runner.Accept(job, _reports);
        await EventuallyAsync(() => _reports.Of<JobStarted>().Count == 1, "the job to start");
        runner.Stop(job.JobId);

        (await ExitOfAsync(job.JobId)).Stopped.Should().BeTrue();
        _reports.Of<JobExited>().Should().ContainSingle();
        processes.Prepared.Should().ContainSingle();
    }

    [Fact]
    public async Task Pause_and_resume_reach_the_running_ffmpeg()
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 1, RunsUntilStopped: true));
        var runner = Runner(processes);
        var job = Job(SourceFile(), 16);
        runner.Accept(job, _reports);
        await EventuallyAsync(() => _reports.Of<JobStarted>().Count == 1, "the job to start");

        (await runner.SetPausedAsync(job.JobId, true)).Should().BeTrue();
        processes.Runs.Single().Paused.Should().BeTrue();
        (await runner.SetPausedAsync(job.JobId, false)).Should().BeTrue();
        processes.Runs.Single().Paused.Should().BeFalse();
        (await runner.SetPausedAsync(Guid.NewGuid(), true)).Should().BeFalse();

        runner.Stop(job.JobId);
        await ExitOfAsync(job.JobId);
    }

    [Fact]
    public async Task Shutting_down_hands_each_running_job_back_after_uploading_what_it_finished_and_takes_no_more()
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 2, RunsUntilStopped: true));
        var runner = Runner(processes);
        var job = Job(SourceFile(), 16);
        runner.Accept(job, _reports);
        await EventuallyAsync(() => _server.Uploads.Count == 2, "the finished segments to go up");

        await runner.HandBackAllAsync();

        (await ExitOfAsync(job.JobId)).Should().Be(JobExited.HandBack(job.JobId, "the transcode worker is shutting down"));
        processes.Runs.Single().WasStopped.Should().BeTrue();
        _log.Entries[^1].Should().Be("exited");

        var late = Job(SourceFile(), 16);
        runner.Accept(late, _reports);
        (await ExitOfAsync(late.JobId)).Should().Be(JobExited.HandBack(late.JobId, "this worker is shutting down"));
    }

    [Fact]
    public async Task Jobs_of_a_lost_connection_are_stopped_without_a_word_to_the_server()
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 1, RunsUntilStopped: true));
        var runner = Runner(processes);
        var job = Job(SourceFile(), 16);
        runner.Accept(job, _reports);
        await EventuallyAsync(() => _reports.Of<JobStarted>().Count == 1, "the job to start");

        await runner.AbandonAllAsync();

        processes.Runs.Single().WasStopped.Should().BeTrue();
        runner.RunningJobs.Should().Be(0);
        _reports.Of<JobExited>().Should().BeEmpty();
    }

    [Fact]
    public async Task The_mapped_file_is_read_when_it_has_the_servers_size_and_the_server_is_asked_otherwise()
    {
        SourceFile("worker-movie.mkv", size: 16);
        var workerCopy = Path.Combine(_root, "worker-movie.mkv");
        var processes = new ScriptedProcesses(_ => new Script(Segments: 1));
        var runner = Runner(processes, mappings: [$"/srv/media => {_root}"]);
        var same = Job("/srv/media/worker-movie.mkv", 16);
        var otherSize = Job("/srv/media/worker-movie.mkv", 17);

        runner.Accept(same, _reports);
        await ExitOfAsync(same.JobId);
        runner.Accept(otherSize, _reports);
        await ExitOfAsync(otherSize.JobId);

        processes.Prepared[0].Job.SourceFile.Should().Be(workerCopy);
        processes.Prepared[0].Token.Should().BeNull();
        processes.Prepared[1].Job.SourceFile.Should().Be($"http://server.test/vora/api/workers/jobs/{otherSize.JobId:N}/source");
        processes.Prepared[1].Token.Should().Be(Token);
    }

    [Fact]
    public async Task The_arguments_sent_back_never_carry_the_job_token()
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 1));
        var runner = Runner(processes);
        var job = Job("/not/on/this/worker.mkv", 16);

        runner.Accept(job, _reports);
        await ExitOfAsync(job.JobId);

        var started = _reports.Of<JobStarted>().Single();
        started.Arguments.Should().NotContain(argument => argument.Contains(Token, StringComparison.Ordinal));
        started.Arguments.Should().Contain($"{WorkerProtocol.JobTokenHeader}: ***\r\n");
    }

    [Fact]
    public async Task The_worker_picks_its_own_gpu_and_honours_what_the_server_wants_of_it()
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 1));
        var runner = Runner(processes, maxGpu: 4, maxCpu: 4, accelerators: [Sdr, Hdr]);
        var source = SourceFile();
        var hdrDecision = new PlaybackDecisionVM
        {
            Decision = StreamingState.Transcode,
            VideoStrategy = "Transcode",
            TargetVideoCodec = VideoCodec.Hevc,
            SourceHdrType = "HDR10",
            OutputHdrType = "HDR10"
        };
        var jobs = new[]
        {
            Job(source, 16, JobHardware.GpuEncode),
            Job(source, 16, JobHardware.GpuEncode, decision: hdrDecision),
            Job(source, 16, JobHardware.GpuDecode),
            Job(source, 16, JobHardware.Cpu)
        };

        foreach (var job in jobs)
        {
            runner.Accept(job, _reports);
            await ExitOfAsync(job.JobId);
        }

        processes.Prepared.Select(prepared => prepared.Job.Hardware).Should().Equal(
            new TranscodeHardware(Sdr, true),
            new TranscodeHardware(Hdr, true),
            new TranscodeHardware(Sdr, false),
            null);
        _reports.Of<JobStarted>().Select(started => (started.Accelerator, started.EncodesOnGpu)).Should().Equal(
            (WorkerAccelerator.From(Sdr), true),
            (WorkerAccelerator.From(Hdr), true),
            (WorkerAccelerator.From(Sdr), false),
            ((WorkerAccelerator?)null, false));
    }

    [Fact]
    public async Task A_gpu_job_for_a_worker_whose_gpu_failed_its_tests_is_handed_back()
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 1));
        var runner = Runner(processes, accelerators: []);
        var job = Job(SourceFile(), 16, JobHardware.GpuEncode);

        runner.Accept(job, _reports);

        (await ExitOfAsync(job.JobId)).Should().Be(JobExited.HandBack(job.JobId, "no GPU on this worker passed its tests"));
        processes.Prepared.Should().BeEmpty();
    }

    [Theory]
    [InlineData("../{key}_%d.ts", "_ffmpeg_{key}.m3u8")]
    [InlineData("{other}_%d.ts", "_ffmpeg_{key}.m3u8")]
    [InlineData("{key}_%d.ts", "/tmp/_ffmpeg_{key}.m3u8")]
    [InlineData("{key}_%d.part", "_ffmpeg_{key}.m3u8")]
    public async Task A_job_naming_files_this_worker_does_not_write_is_refused_without_running(string segments, string playlist)
    {
        var processes = new ScriptedProcesses(_ => new Script(Segments: 1));
        var runner = Runner(processes);
        var valid = Job(SourceFile(), 16);
        string Name(string pattern) => pattern.Replace("{key}", valid.MediaItemId.ToString()).Replace("{other}", Guid.NewGuid().ToString());
        var job = valid with { SegmentFileName = Name(segments), PlaylistFileName = Name(playlist) };

        runner.Accept(job, _reports);

        (await ExitOfAsync(job.JobId)).ExitCode.Should().Be(-1);
        processes.Prepared.Should().BeEmpty();
    }
}
