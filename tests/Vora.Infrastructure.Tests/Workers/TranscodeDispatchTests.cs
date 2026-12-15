using Microsoft.Extensions.Logging;
using NSubstitute;
using Vora.Application.Streaming;
using Vora.Application.Streaming.ViewModels;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;
using Vora.Transcoding.Workers;
using static Vora.Infrastructure.Tests.Workers.TranscodeDispatchHarness;

namespace Vora.Infrastructure.Tests.Workers;

[CollectionDefinition(nameof(TranscodeDispatchTests), DisableParallelization = true)]
public sealed class TranscodeDispatchCollection;

[Collection(nameof(TranscodeDispatchTests))]
public sealed class TranscodeDispatchTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Func<string, StartJob, Task> UploadsItsFirstSegment(TranscodeDispatchHarness harness) => async (connectionId, job) =>
    {
        harness.Workers.Report(connectionId, job);
        await harness.Workers.UploadAsync(job, job.Launch.StartSegment);
    };

    [Fact]
    public async Task A_transcode_with_a_free_worker_runs_there_without_taking_a_server_slot()
    {
        using var harness = new TranscodeDispatchHarness(gpu: false);
        var worker = harness.Connect("node-a", maxGpu: 0, maxCpu: 1);
        harness.Workers.OnStart = UploadsItsFirstSegment(harness);
        var decision = Decision();
        var key = decision.MediaItemId;

        try
        {
            await harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);

            var job = await harness.NextJobAsync(1, on: worker);
            job.MediaItemId.Should().Be(key);
            job.SegmentFileName.Should().Be($"{key}_%d.ts");
            job.PlaylistFileName.Should().Be($"_ffmpeg_{key}.m3u8");
            job.Source.Should().Be(new JobInput(harness.Source, 1234, $"/api/workers/jobs/{job.JobId:N}/source"));
            job.Hardware.Should().Be(JobHardware.Cpu);
            job.Launch.Should().Be(SegmentLaunch.Uniform(0));
            job.Options.Should().Be(TranscodeOptions.From(harness.Settings));
            job.Decision.Should().BeSameAs(decision);
            job.Token.Should().HaveLength(64);
            job.ToString().Should().NotContain(job.Token);

            File.Exists(Path.Combine(harness.Output, $"{key}_0.ts")).Should().BeTrue();
            File.ReadAllText(Path.Combine(harness.Output, $"{key}.m3u8")).Should().Contain($"{key}_14.ts");
            harness.Transcoder.IsMediaTranscoding(key).Should().BeTrue();
            (harness.Transcoder.GetStatus(key)?.VideoEncoder).Should().Be("libx264");
            FFmpegTranscodeService.RunningEncodes(Guid.Empty).Should().HaveSameCount(FFmpegTranscodeService.RunningEncodes(key), "a worker's encode is not one of the server's");
            await harness.Slots.DidNotReceiveWithAnyArgs().HoldAsync(TestContext.Current.CancellationToken);
            harness.Slots.DidNotReceiveWithAnyArgs().Assign(default, default, default, default);
            harness.Messages.Should().Contain($"The transcode of {key} goes to transcode worker node-a on a CPU slot.");
            harness.Messages.Should().Contain(message => message.StartsWith($"FFmpeg transcode launched for {key} startSegment=0 on transcode worker node-a with the CPU: ffmpeg -i ", StringComparison.Ordinal));
        }
        finally
        {
            await harness.Transcoder.StopTranscodeSessionAsync(key);
        }

        harness.Workers.Stopped.Should().ContainSingle().Which.Should().Be((worker, harness.Workers.Started.Single().Job.JobId));
        harness.Jobs.Loads(Guid.Empty).Should().BeEmpty();
    }

    [Fact]
    public async Task A_gpu_session_goes_to_a_gpu_slot_and_a_session_keeping_hdr_to_a_gpu_that_passed_the_10_bit_test()
    {
        using var harness = new TranscodeDispatchHarness(gpu: true);
        harness.Connect("node-a", maxGpu: 2, maxCpu: 0);
        var hdr = harness.Connect("node-b", maxGpu: 1, maxCpu: 0, encodesHdr: true);
        harness.Workers.OnStart = UploadsItsFirstSegment(harness);
        var decision = Decision();
        decision.TargetVideoCodec = Vora.Domain.Enums.VideoCodec.Hevc;
        decision.SourceHdrType = "HDR10";
        decision.OutputHdrType = "HDR10";

        try
        {
            await harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);

            var job = await harness.NextJobAsync(1, on: hdr);
            job.Hardware.Should().Be(JobHardware.GpuEncode);
            harness.Messages.Should().NotContain(message => message.Contains("tone-mapped", StringComparison.Ordinal));
        }
        finally
        {
            await harness.Transcoder.StopTranscodeSessionAsync(decision.MediaItemId);
        }
    }

    [Fact]
    public async Task With_no_worker_free_the_server_runs_it_through_its_own_slots_as_before()
    {
        var slots = Substitute.For<IEncodeSlots>();
        slots.HoldAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IDisposable>());
        slots.Assign(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<int>()).Returns(new EncodeSlot(false, "Maximum CPU transcodes reached."));
        using var harness = new TranscodeDispatchHarness(gpu: false, slots);
        harness.Connect("node-a", maxGpu: 2, maxCpu: 0);
        var decision = Decision();

        var start = () => harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);

        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage("Maximum CPU transcodes reached.");
        slots.Received(1).Assign(decision.MediaItemId, false, harness.Settings.MaxGpuTranscodes, harness.Settings.MaxCpuTranscodes);
        harness.Workers.Started.Should().BeEmpty();
    }

    [Fact]
    public async Task A_seek_relaunches_on_the_same_worker_even_when_another_is_emptier()
    {
        using var harness = new TranscodeDispatchHarness(gpu: false);
        var first = harness.Connect("node-b", maxGpu: 0, maxCpu: 2);
        harness.Workers.OnStart = UploadsItsFirstSegment(harness);
        var decision = Decision(startSeconds: 40);
        var key = decision.MediaItemId;

        try
        {
            await harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);
            var opening = await harness.NextJobAsync(1, on: first);
            opening.Launch.StartSegment.Should().Be(10);
            harness.Connect("node-a", maxGpu: 0, maxCpu: 2);
            harness.Transcoder.NotifySegmentServed(key, 10);

            (await harness.Transcoder.EnsureSegmentAvailableAsync(key, 0, Ct)).Should().Be(SegmentAvailability.Ready);

            var seek = await harness.NextJobAsync(2, on: first);
            seek.Launch.StartSegment.Should().Be(0);
            seek.Token.Should().NotBe(opening.Token);
            harness.Workers.Stopped.Should().Equal((first, opening.JobId));
            (await harness.Jobs.ReceiveSegmentAsync(opening.JobId, opening.Token, $"{key}_11.ts", new MemoryStream([1]), Ct))
                .Should().Be(Vora.Application.Workers.SegmentReceipt.UnknownJob, "the seek ended the old launch and its token");
        }
        finally
        {
            await harness.Transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task A_player_asking_again_while_the_first_segment_is_still_coming_gets_the_transcode_already_making_it()
    {
        using var harness = new TranscodeDispatchHarness(gpu: false);
        var worker = harness.Connect("node-a", maxGpu: 0, maxCpu: 2);
        var firstSegmentReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Workers.OnStart = async (connectionId, job) =>
        {
            harness.Workers.Report(connectionId, job);
            await firstSegmentReady.Task;
            await harness.Workers.UploadAsync(job, job.Launch.StartSegment);
        };
        var decision = Decision(startSeconds: 40);
        var key = decision.MediaItemId;

        try
        {
            var asked = harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);
            var opening = await harness.NextJobAsync(1, on: worker);
            var askedAgain = harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, SameRequest(decision), Ct);
            await EventuallyAsync(() => harness.Messages.Any(message => message.StartsWith($"{key} was asked for again", StringComparison.Ordinal)), "the second request to join the first");
            firstSegmentReady.SetResult();

            (await askedAgain).Should().Be(await asked);
            harness.Workers.Started.Should().ContainSingle().Which.Job.JobId.Should().Be(opening.JobId);
            harness.Workers.Stopped.Should().BeEmpty();
            File.Exists(Path.Combine(harness.Output, $"{key}_10.ts")).Should().BeTrue();
            harness.Messages.Should().Contain($"{key} was asked for again with the same settings from segment 10 while its transcode runs; the player gets that transcode rather than a new one that starts over.");
        }
        finally
        {
            await harness.Transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task Asking_for_the_same_title_with_other_settings_still_starts_a_new_transcode()
    {
        using var harness = new TranscodeDispatchHarness(gpu: false);
        var worker = harness.Connect("node-a", maxGpu: 0, maxCpu: 2);
        harness.Workers.OnStart = UploadsItsFirstSegment(harness);
        var decision = Decision(startSeconds: 40);
        var key = decision.MediaItemId;

        try
        {
            await harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);
            var opening = await harness.NextJobAsync(1, on: worker);
            var otherAudio = SameRequest(decision);
            otherAudio.SelectedAudioStreamIndex = 2;

            await harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, otherAudio, Ct);

            (await harness.NextJobAsync(2, on: worker)).Decision.SelectedAudioStreamIndex.Should().Be(2);
            harness.Workers.Stopped.Should().Equal((worker, opening.JobId));
            harness.Messages.Should().NotContain(message => message.Contains("was asked for again", StringComparison.Ordinal));
        }
        finally
        {
            await harness.Transcoder.StopTranscodeSessionAsync(key);
        }
    }

    private static PlaybackDecisionVM SameRequest(PlaybackDecisionVM decision)
    {
        var again = Decision(decision.StartPositionSeconds);
        again.MediaItemId = decision.MediaItemId;
        return again;
    }

    [Fact]
    public async Task A_worker_that_leaves_mid_stream_hands_the_session_to_another_worker_from_the_first_segment_not_yet_here()
    {
        using var harness = new TranscodeDispatchHarness(gpu: false);
        var leaving = harness.Connect("node-a", maxGpu: 0, maxCpu: 1);
        var staying = harness.Connect("node-b", maxGpu: 0, maxCpu: 1);
        harness.Workers.OnStart = UploadsItsFirstSegment(harness);
        var decision = Decision();
        var key = decision.MediaItemId;

        try
        {
            await harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);
            var job = await harness.NextJobAsync(1, on: leaving);
            await harness.Workers.UploadAsync(job, 1, 2, 3);

            harness.Leave(leaving);

            var moved = await harness.NextJobAsync(2, on: staying);
            moved.Launch.Should().Be(SegmentLaunch.Uniform(4));
            (await harness.Transcoder.EnsureSegmentAvailableAsync(key, 4, Ct)).Should().Be(SegmentAvailability.Ready);
            harness.Messages.Should().Contain($"Transcode worker node-a handed back the transcode of {key}: the transcode worker disconnected");
            harness.Messages.Should().Contain($"The transcode of {key} moves from transcode worker node-a to transcode worker node-b from segment 4.");
            harness.Transcoder.GetStatus(key)!.RetriedOnCpu.Should().BeFalse();
        }
        finally
        {
            await harness.Transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task A_worker_that_leaves_with_no_other_worker_free_hands_the_session_to_the_server_through_its_slots()
    {
        var slots = Substitute.For<IEncodeSlots>();
        slots.HoldAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IDisposable>());
        slots.Assign(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<int>()).Returns(new EncodeSlot(false, "Maximum CPU transcodes reached."));
        using var harness = new TranscodeDispatchHarness(gpu: false, slots);
        var leaving = harness.Connect("node-a", maxGpu: 0, maxCpu: 1);
        harness.Workers.OnStart = UploadsItsFirstSegment(harness);
        var decision = Decision();
        var key = decision.MediaItemId;

        try
        {
            await harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);
            var job = await harness.NextJobAsync(1, on: leaving);
            await harness.Workers.UploadAsync(job, 1);
            slots.DidNotReceiveWithAnyArgs().Assign(default, default, default, default);

            harness.Leave(leaving);

            await EventuallyAsync(() => harness.Messages.Any(message => message.Contains("could not move", StringComparison.Ordinal)), "the move to the server");
            slots.Received(1).Assign(key, false, harness.Settings.MaxGpuTranscodes, harness.Settings.MaxCpuTranscodes);
            harness.Logs.Entries.Should().Contain((LogLevel.Error, $"The transcode of {key} could not move from transcode worker node-a to this server: Maximum CPU transcodes reached."));
        }
        finally
        {
            await harness.Transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task A_gpu_failure_on_a_worker_retries_on_that_workers_cpu_when_it_offers_cpu_slots()
    {
        using var harness = new TranscodeDispatchHarness(gpu: true);
        var worker = harness.Connect("node-a", maxGpu: 1, maxCpu: 1);
        harness.Workers.OnStart = UploadsItsFirstSegment(harness);
        var decision = Decision();
        var key = decision.MediaItemId;

        try
        {
            await harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);
            var gpuJob = await harness.NextJobAsync(1, on: worker);
            gpuJob.Hardware.Should().Be(JobHardware.GpuEncode);
            await harness.Workers.UploadAsync(gpuJob, 1);

            harness.Workers.Exit(worker, gpuJob, 1);

            var cpuJob = await harness.NextJobAsync(2, on: worker);
            cpuJob.Hardware.Should().Be(JobHardware.Cpu);
            cpuJob.Launch.StartSegment.Should().Be(2);
            await EventuallyAsync(() => harness.Transcoder.GetStatus(key) is not null, "the CPU job to report its start");
            harness.Transcoder.GetStatus(key)!.RetriedOnCpu.Should().BeTrue();
            harness.Logs.Entries.Should().Contain(entry => entry.Level == LogLevel.Error
                && entry.Message.StartsWith($"FFmpeg transcode on transcode worker node-a exited with code 1 for {key}.", StringComparison.Ordinal)
                && entry.Message.Contains("Cannot load libnvidia-encode.so.1", StringComparison.Ordinal));
            harness.Messages.Should().Contain($"GPU transcode failed for {key} on transcode worker node-a; retrying on its CPU from segment 2.");
        }
        finally
        {
            await harness.Transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task A_gpu_failure_on_a_worker_without_cpu_slots_retries_on_the_servers_cpu()
    {
        var slots = Substitute.For<IEncodeSlots>();
        slots.HoldAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IDisposable>());
        slots.Assign(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<int>()).Returns(new EncodeSlot(false, "Maximum CPU transcodes reached."));
        using var harness = new TranscodeDispatchHarness(gpu: true, slots);
        var worker = harness.Connect("node-a", maxGpu: 1, maxCpu: 0);
        harness.Workers.OnStart = UploadsItsFirstSegment(harness);
        var decision = Decision();
        var key = decision.MediaItemId;

        try
        {
            await harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);
            var gpuJob = await harness.NextJobAsync(1, on: worker);

            harness.Workers.Exit(worker, gpuJob, 1);

            await EventuallyAsync(() => harness.Messages.Any(message => message.Contains("could not move", StringComparison.Ordinal)), "the retry on the server");
            slots.Received(1).Assign(key, false, harness.Settings.MaxGpuTranscodes, harness.Settings.MaxCpuTranscodes);
            harness.Workers.Started.Should().ContainSingle();
        }
        finally
        {
            await harness.Transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task A_worker_that_hands_a_job_straight_back_has_it_placed_on_another()
    {
        using var harness = new TranscodeDispatchHarness(gpu: false);
        var draining = harness.Connect("node-a", maxGpu: 0, maxCpu: 1);
        var other = harness.Connect("node-b", maxGpu: 0, maxCpu: 1);
        harness.Workers.OnStart = async (connectionId, job) =>
        {
            if (connectionId == draining)
            {
                harness.Jobs.Exited(connectionId, JobExited.HandBack(job.JobId, "this worker is shutting down"));
                return;
            }
            await UploadsItsFirstSegment(harness)(connectionId, job);
        };
        var decision = Decision();

        try
        {
            await harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);

            (await harness.NextJobAsync(2, on: other)).Launch.StartSegment.Should().Be(0);
            harness.Messages.Should().Contain($"Transcode worker node-a handed back the transcode of {decision.MediaItemId}: this worker is shutting down");
        }
        finally
        {
            await harness.Transcoder.StopTranscodeSessionAsync(decision.MediaItemId);
        }
    }

    [Fact]
    public async Task A_clean_exit_reported_after_the_uploads_records_where_the_file_ends()
    {
        using var harness = new TranscodeDispatchHarness(gpu: false);
        var worker = harness.Connect("node-a", maxGpu: 0, maxCpu: 1);
        harness.Workers.OnStart = UploadsItsFirstSegment(harness);
        var decision = Decision();
        var key = decision.MediaItemId;

        try
        {
            await harness.Transcoder.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);
            var job = await harness.NextJobAsync(1, on: worker);
            await harness.Workers.UploadAsync(job, 1, 2, 3, 4, 5, 6, 7);

            harness.Workers.Exit(worker, job, 0);

            await EventuallyAsync(() => !harness.Transcoder.IsMediaTranscoding(key), "the job to end");
            (await harness.Transcoder.EnsureSegmentAvailableAsync(key, 8, Ct)).Should().Be(SegmentAvailability.PastTheEnd);
            (await harness.Transcoder.EnsureSegmentAvailableAsync(key, 7, Ct)).Should().Be(SegmentAvailability.Ready);
        }
        finally
        {
            await harness.Transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task Pausing_and_resuming_a_workers_transcode_goes_to_that_worker()
    {
        using var harness = new TranscodeDispatchHarness(gpu: false);
        var worker = harness.Connect("node-a", maxGpu: 0, maxCpu: 1);
        var run = harness.Transcoder;
        harness.Workers.OnStart = UploadsItsFirstSegment(harness);
        harness.Settings.TranscoderThrottleBuffer = 30;
        var decision = Decision();
        var key = decision.MediaItemId;

        try
        {
            await run.StartTranscodeSessionAsync(harness.Source, harness.Output, decision, Ct);
            var job = await harness.NextJobAsync(1, on: worker);
            await harness.Workers.UploadAsync(job, Enumerable.Range(1, 9).ToArray());
            run.NotifySegmentServed(key, 0);

            await run.ThrottleAsync(new Vora.Transcoding.TranscodeHost(HasJellyfinFfmpeg: true, CanUseGpuHdrTonemap: false), Ct);
            harness.Workers.Paused.Should().Equal((worker, job.JobId, true));
            run.GetStatus(key)!.Paused.Should().BeTrue();

            (await run.EnsureSegmentAvailableAsync(key, 3, Ct)).Should().Be(SegmentAvailability.Ready);
            run.NotifySegmentServed(key, 9);
            await run.ThrottleAsync(new Vora.Transcoding.TranscodeHost(HasJellyfinFfmpeg: true, CanUseGpuHdrTonemap: false), Ct);
            harness.Workers.Paused.Should().Equal((worker, job.JobId, true), (worker, job.JobId, false));
        }
        finally
        {
            await run.StopTranscodeSessionAsync(key);
        }
    }
}
