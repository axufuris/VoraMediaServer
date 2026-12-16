extern alias worker;

using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Api.Tests.Infra;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Settings;
using Vora.Transcoding.Workers;
using worker::Vora.Worker.Connection;
using static Vora.Api.Tests.Workers.DispatchKit;
using static Vora.Api.Tests.Workers.WorkerTestKit;

namespace Vora.Api.Tests.Workers;

public sealed class TranscodeDispatchEndToEndTests(VoraApiTestFactory factory, DispatchClip clip) : IClassFixture<VoraApiTestFactory>, IClassFixture<DispatchClip>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly CapturedLogs _logs = new();
    private readonly string _transcode = Path.Combine(clip.Root, "transcode-" + Guid.NewGuid().ToString("N"));

    private ServerSetting Settings() => new()
    {
        TranscoderTempDirectory = _transcode,
        UseHardwareAcceleration = false,
        UseHardwareEncoding = false,
        TranscoderThrottleBuffer = 30
    };

    private WebApplicationFactory<Program> Host(bool dispatch) => factory.WithWorkers(JoinToken, logs: _logs, dispatch: dispatch, settings: Settings());

    private TestWorker Worker(WebApplicationFactory<Program> host, string name, int maxCpu = 1, IReadOnlyList<string>? mappings = null, Func<int, IServerLink>? openLink = null)
    {
        var opened = 0;
        return new TestWorker(
            name,
            host.Server.BaseAddress,
            () => openLink?.Invoke(Interlocked.Increment(ref opened)) ?? Link(host, JoinToken),
            () => new HttpClient(host.Server.CreateHandler()) { BaseAddress = host.Server.BaseAddress },
            maxCpu,
            Path.Combine(clip.Root, $"worker-{name}-{Guid.NewGuid():N}"),
            mappings ?? []);
    }

    private IEnumerable<string> Messages => _logs.Entries.Select(entry => entry.Message);

    private static async Task RegisteredAsync(WebApplicationFactory<Program> host, int count)
    {
        using var admin = Admin(host);
        await EventuallyAsync(async () => (await ListAsync(admin)).Count == count, $"{count} worker(s) to register");
    }

    private void SkipWithoutFfmpeg() => Assert.SkipUnless(clip.Available, Ffmpeg.SkipReason);

    [Fact]
    public async Task With_dispatch_on_a_transcode_runs_on_the_worker_and_its_segments_are_served_from_the_server()
    {
        SkipWithoutFfmpeg();
        await using var host = Host(dispatch: true);
        await using var node = Worker(host, "node-a");
        await RegisteredAsync(host, 1);
        var transcoder = host.Services.GetRequiredService<ITranscodeService>();
        var decision = DispatchClip.Decision();
        var key = decision.MediaItemId;
        using var client = host.CreateClient();
        var token = HlsToken(host.Services, key);

        try
        {
            var playlist = await transcoder.StartTranscodeSessionAsync(clip.File, _transcode, decision, Ct);

            Path.GetFileName(playlist).Should().Be($"{key}.m3u8");
            (await client.GetStringAsync($"/api/streaming/hls/s/{token}/{key}.m3u8", Ct)).Should().Contain($"{key}_29.ts");
            var first = Ffmpeg.Probe(await SegmentAsync(client, token, key, 0), clip.Root);
            first.Should().BeEquivalentTo(new { Codec = "h264", Width = 640, Height = 360 });
            var second = Ffmpeg.Probe(await SegmentAsync(client, token, key, 1), clip.Root);
            (second.StartSeconds - first.StartSeconds).Should().BeApproximately(4, 0.1);

            node.Jobs.Started.Should().ContainSingle().Which.MediaItemId.Should().Be(key);
            node.Messages.Should().Contain(message => message.Contains($"reading {clip.File} on this worker", StringComparison.Ordinal));
            Messages.Should().Contain($"The transcode of {key} goes to transcode worker node-a on a CPU slot.");
            Messages.Should().Contain(message => message.StartsWith($"FFmpeg transcode launched for {key} startSegment=0 on transcode worker node-a with the CPU: ffmpeg ", StringComparison.Ordinal)
                && message.Contains(node.Temp, StringComparison.Ordinal));
            Messages.Should().NotContain(message => message.StartsWith($"FFmpeg transcode launched for {key} startSegment=0: ", StringComparison.Ordinal));

            for (var segment = 2; segment < DispatchClip.Segments; segment++) await SegmentAsync(client, token, key, segment);
            await EventuallyAsync(() => Task.FromResult(!transcoder.IsMediaTranscoding(key)), "the worker's job to end");
            (await client.GetAsync($"/api/streaming/hls/s/{token}/{key}_{DispatchClip.Segments + 5}.ts", Ct)).StatusCode.Should().Be(HttpStatusCode.Gone, "the worker reported its clean exit only after its last upload");
            node.Messages.Should().Contain(message => message.EndsWith("ended: finished.", StringComparison.Ordinal));
            Messages.Should().NotContain(message => message.Contains("handed back", StringComparison.Ordinal));
            await EventuallyAsync(() => Task.FromResult(!Directory.Exists(Path.Combine(node.Temp, "jobs")) || !Directory.EnumerateFileSystemEntries(Path.Combine(node.Temp, "jobs")).Any()), "the worker to clean up");
        }
        finally
        {
            await transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task On_a_worker_whose_gpu_passed_its_tests_a_transcode_takes_a_gpu_slot_and_encodes_on_that_gpu()
    {
        SkipWithoutFfmpeg();
        var survey = new RegistrationBuilder(new worker::Vora.Worker.SelfTest.ThisMachine(NullLogger<worker::Vora.Worker.SelfTest.ThisMachine>.Instance), NullLogger<RegistrationBuilder>.Instance);
        var accelerators = (await survey.DetectAsync(new RunSettings(new Uri("http://localhost/"), JoinToken, "gpu-survey", 1, 0, []), Ct)).Accelerators;
        Assert.SkipWhen(accelerators.Count == 0, "Needs a GPU that passes the worker's hardware tests.");
        var settings = Settings();
        settings.UseHardwareAcceleration = true;
        settings.UseHardwareEncoding = true;
        await using var host = factory.WithWorkers(JoinToken, logs: _logs, dispatch: true, settings: settings);
        await using var node = new TestWorker(
            "node-gpu",
            host.Server.BaseAddress,
            () => Link(host, JoinToken),
            () => new HttpClient(host.Server.CreateHandler()) { BaseAddress = host.Server.BaseAddress },
            0,
            Path.Combine(clip.Root, $"worker-gpu-{Guid.NewGuid():N}"),
            [],
            maxGpu: 1,
            accelerators: accelerators);
        await RegisteredAsync(host, 1);
        var transcoder = host.Services.GetRequiredService<ITranscodeService>();
        var decision = DispatchClip.Decision();
        var key = decision.MediaItemId;
        using var client = host.CreateClient();
        var token = HlsToken(host.Services, key);

        try
        {
            await transcoder.StartTranscodeSessionAsync(clip.File, _transcode, decision, Ct);

            node.Jobs.Started.Should().ContainSingle().Which.Hardware.Should().Be(JobHardware.GpuEncode);
            Messages.Should().Contain($"The transcode of {key} goes to transcode worker node-gpu on a GPU slot.");
            Messages.Should().Contain(message => message.StartsWith($"FFmpeg transcode launched for {key} startSegment=0 on transcode worker node-gpu with {accelerators[0].Describe()}: ffmpeg ", StringComparison.Ordinal));
            transcoder.GetStatus(key)!.EncodeHardware.Should().NotBeNull().And.NotBe("CPU");
            Ffmpeg.Probe(await SegmentAsync(client, token, key, 5), clip.Root).Should().BeEquivalentTo(new { Codec = "h264", Width = 640, Height = 360 });
        }
        finally
        {
            await transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task A_remux_cut_at_the_files_keyframes_runs_on_a_worker_with_a_cpu_slot_and_every_segment_arrives_whole()
    {
        SkipWithoutFfmpeg();
        await using var host = Host(dispatch: true);
        await using var node = Worker(host, "node-a");
        await RegisteredAsync(host, 1);
        var transcoder = host.Services.GetRequiredService<ITranscodeService>();
        var decision = DispatchClip.Decision();
        decision.Decision = Vora.Domain.Enums.StreamingState.Remux;
        decision.VideoStrategy = "Copy";
        decision.AudioStrategy = "Copy";
        var key = decision.MediaItemId;
        using var client = host.CreateClient();
        var token = HlsToken(host.Services, key);

        try
        {
            await transcoder.StartTranscodeSessionAsync(clip.File, _transcode, decision, Ct);

            var job = node.Jobs.Started.Should().ContainSingle().Subject;
            job.SegmentFileName.Should().Be($"{key}_%d.part");
            job.PlaylistFileName.Should().Be($"_ffmpeg_{key}.list");
            job.Launch.CutTimes.Should().NotBeNullOrEmpty();
            var playlist = await client.GetStringAsync($"/api/streaming/hls/s/{token}/{key}.m3u8", Ct);
            var segments = playlist.Split('\n').Count(line => line.StartsWith($"{key}_", StringComparison.Ordinal));
            segments.Should().BeGreaterThan(10);
            var starts = new List<double>();
            for (var segment = 0; segment < segments; segment++)
            {
                var facts = Ffmpeg.Probe(await SegmentAsync(client, token, key, segment), clip.Root);
                facts.Codec.Should().Be("h264");
                starts.Add(facts.StartSeconds);
            }
            starts.Should().BeInAscendingOrder();
            Directory.EnumerateFiles(_transcode, "*.part").Should().BeEmpty("the server only ever receives finished segments");
            File.Exists(Path.Combine(_transcode, $"_ffmpeg_{key}.list")).Should().BeFalse();
            await EventuallyAsync(() => Task.FromResult(node.Messages.Any(message => message.EndsWith("ended: finished.", StringComparison.Ordinal))), "the worker's remux to finish");
        }
        finally
        {
            await transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task A_seek_relaunches_on_the_same_worker()
    {
        SkipWithoutFfmpeg();
        await using var host = Host(dispatch: true);
        await using var first = Worker(host, "node-b");
        await RegisteredAsync(host, 1);
        var transcoder = host.Services.GetRequiredService<ITranscodeService>();
        var decision = DispatchClip.Decision(startSeconds: 40);
        var key = decision.MediaItemId;
        using var client = host.CreateClient();
        var token = HlsToken(host.Services, key);

        try
        {
            await transcoder.StartTranscodeSessionAsync(clip.File, _transcode, decision, Ct);
            await SegmentAsync(client, token, key, 10);
            await using var emptier = Worker(host, "node-a");
            await RegisteredAsync(host, 2);

            var opening = Ffmpeg.Probe(await SegmentAsync(client, token, key, 0), clip.Root);

            first.Jobs.Started.Select(job => job.Launch.StartSegment).Should().Equal(10, 0);
            emptier.Jobs.Started.Should().BeEmpty();
            opening.Codec.Should().Be("h264");
            Messages.Should().Contain(message => message.StartsWith($"Seek-restart triggered for {key} segment=0 currentStart=10", StringComparison.Ordinal));
        }
        finally
        {
            await transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task Disconnecting_the_worker_mid_stream_resumes_the_session_on_the_server_with_no_gap()
    {
        SkipWithoutFfmpeg();
        Assert.SkipUnless(Ffmpeg.IsJellyfin(), Ffmpeg.JellyfinSkipReason);
        await using var host = Host(dispatch: true);
        DroppableLink? joinedLink = null;
        await using var node = Worker(host, "node-a", openLink: _ =>
        {
            if (joinedLink is { Dropped: true }) return Link(host, "a-join-token-that-ends-the-worker");
            joinedLink = new DroppableLink(Link(host, JoinToken));
            return joinedLink;
        });
        await RegisteredAsync(host, 1);
        var transcoder = host.Services.GetRequiredService<ITranscodeService>();
        var decision = DispatchClip.Decision();
        var key = decision.MediaItemId;
        using var client = host.CreateClient();
        var token = HlsToken(host.Services, key);

        try
        {
            await transcoder.StartTranscodeSessionAsync(clip.File, _transcode, decision, Ct);
            await SegmentAsync(client, token, key, 0);
            await EventuallyAsync(async () =>
            {
                await transcoder.ThrottleAsync(Ct);
                return transcoder.GetStatus(key)?.Paused == true;
            }, "the throttle to pause the worker's transcode");
            await Task.Delay(TimeSpan.FromSeconds(1), Ct);
            var resumeAt = FirstMissing(_transcode, key);
            resumeAt.Should().BeInRange(8, DispatchClip.Segments - 2, "the worker is paused part way through");

            await (joinedLink ?? throw new InvalidOperationException("The worker never connected.")).DropAsync();

            await EventuallyAsync(() => Task.FromResult(Messages.Contains($"The transcode of {key} moves from transcode worker node-a to this server from segment {resumeAt}.")), "the session to move to the server");
            (await node.Run.WaitAsync(TimeSpan.FromSeconds(30), Ct)).Should().Be(1, "the second connection's wrong token ends the worker");
            node.Jobs.Started.Should().ContainSingle();
            Messages.Should().Contain(message => message.StartsWith($"FFmpeg transcode launched for {key} startSegment={resumeAt}: ffmpeg ", StringComparison.Ordinal));

            var starts = new List<double>();
            for (var segment = 0; segment < DispatchClip.Segments; segment++)
            {
                starts.Add(Ffmpeg.Probe(await SegmentAsync(client, token, key, segment), clip.Root).StartSeconds);
            }
            starts.Zip(starts.Skip(1), (earlier, later) => later - earlier).Should().AllSatisfy(step => step.Should().BeApproximately(4, 0.1));
        }
        finally
        {
            await transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task A_worker_told_to_stop_hands_its_session_to_another_worker_which_carries_on_with_no_gap()
    {
        SkipWithoutFfmpeg();
        Assert.SkipUnless(Ffmpeg.IsJellyfin(), Ffmpeg.JellyfinSkipReason);
        await using var host = Host(dispatch: true);
        await using var stopping = Worker(host, "node-a");
        await RegisteredAsync(host, 1);
        var transcoder = host.Services.GetRequiredService<ITranscodeService>();
        var decision = DispatchClip.Decision();
        var key = decision.MediaItemId;
        using var client = host.CreateClient();
        var token = HlsToken(host.Services, key);

        try
        {
            await transcoder.StartTranscodeSessionAsync(clip.File, _transcode, decision, Ct);
            await SegmentAsync(client, token, key, 0);
            await EventuallyAsync(async () =>
            {
                await transcoder.ThrottleAsync(Ct);
                return transcoder.GetStatus(key)?.Paused == true;
            }, "the throttle to pause the worker's transcode");
            await using var staying = Worker(host, "node-b");
            await RegisteredAsync(host, 2);

            (await stopping.StopAsync()).Should().Be(0);

            await EventuallyAsync(() => Task.FromResult(staying.Jobs.Started.Count == 1), "the session to move to the other worker");
            var resumeAt = staying.Jobs.Started.Single().Launch.StartSegment;
            resumeAt.Should().BeInRange(8, DispatchClip.Segments - 1);
            Messages.Should().Contain($"Transcode worker node-a handed back the transcode of {key}: the transcode worker is shutting down");
            Messages.Should().Contain($"The transcode of {key} moves from transcode worker node-a to transcode worker node-b from segment {resumeAt}.");

            var starts = new List<double>();
            for (var segment = 0; segment < DispatchClip.Segments; segment++)
            {
                starts.Add(Ffmpeg.Probe(await SegmentAsync(client, token, key, segment), clip.Root).StartSeconds);
            }
            starts.Zip(starts.Skip(1), (earlier, later) => later - earlier).Should().AllSatisfy(step => step.Should().BeApproximately(4, 0.1));
        }
        finally
        {
            await transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task With_dispatch_off_the_server_transcodes_and_nothing_goes_to_the_worker()
    {
        SkipWithoutFfmpeg();
        await using var host = Host(dispatch: false);
        await using var node = Worker(host, "node-a");
        await RegisteredAsync(host, 1);
        var transcoder = host.Services.GetRequiredService<ITranscodeService>();
        var decision = DispatchClip.Decision();
        var key = decision.MediaItemId;
        using var client = host.CreateClient();
        var token = HlsToken(host.Services, key);

        try
        {
            await transcoder.StartTranscodeSessionAsync(clip.File, _transcode, decision, Ct);

            Ffmpeg.Probe(await SegmentAsync(client, token, key, 0), clip.Root).Codec.Should().Be("h264");
            node.Jobs.Started.Should().BeEmpty();
            Messages.Should().Contain(message => message.StartsWith($"FFmpeg transcode launched for {key} startSegment=0: ffmpeg ", StringComparison.Ordinal));
            Messages.Should().NotContain(message => message.Contains("transcode worker node-a", StringComparison.Ordinal) && message.Contains(key.ToString(), StringComparison.Ordinal));
            host.Services.GetService<Vora.Infrastructure.Workers.TranscodeWorkerDispatch>().Should().BeNull();
            (await client.GetAsync($"/api/workers/jobs/{Guid.NewGuid():N}/source", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await client.PutAsync($"/api/workers/jobs/{Guid.NewGuid():N}/segments/{key}_0.ts", new ByteArrayContent([1]), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await transcoder.StopTranscodeSessionAsync(key);
        }
    }

    [Fact]
    public async Task A_worker_that_cannot_see_the_file_reads_it_from_the_server_over_http_with_its_job_token()
    {
        SkipWithoutFfmpeg();
        await using var host = Host(dispatch: true);
        host.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        host.StartServer();
        var address = new Uri(host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        await using var node = new TestWorker(
            "node-a",
            address,
            () => new SignalRServerLink(new Uri(address, WorkerProtocol.HubPath), JoinToken),
            () => new HttpClient(),
            1,
            Path.Combine(clip.Root, $"worker-http-{Guid.NewGuid():N}"),
            [$"{clip.Folder} => {Path.Combine(clip.Root, "not-mounted-here")}"]);
        var transcoder = host.Services.GetRequiredService<ITranscodeService>();
        var decision = DispatchClip.Decision(startSeconds: 60);
        var key = decision.MediaItemId;
        using var client = new HttpClient { BaseAddress = address };
        var token = HlsToken(host.Services, key);
        using var admin = new HttpClient { BaseAddress = address };
        admin.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true));
        await EventuallyAsync(async () => (await ListAsync(admin)).Count == 1, "the worker to register over a real port");

        try
        {
            await transcoder.StartTranscodeSessionAsync(clip.File, _transcode, decision, Ct);

            var job = node.Jobs.Started.Should().ContainSingle().Subject;
            node.Messages.Should().Contain(message => message.Contains("reading the server over HTTP", StringComparison.Ordinal));
            Ffmpeg.Probe(await SegmentAsync(client, token, key, 15), clip.Root).Should().BeEquivalentTo(new { Codec = "h264", Width = 640, Height = 360 });
            Messages.Should().Contain(message => message.Contains($"on transcode worker node-a with the CPU: ffmpeg ", StringComparison.Ordinal)
                && message.Contains($"{WorkerProtocol.JobTokenHeader}: ***", StringComparison.Ordinal)
                && message.Contains(WorkerProtocol.SourcePath(job.JobId), StringComparison.Ordinal));
            Messages.Should().NotContain(message => message.Contains(job.Token, StringComparison.Ordinal));
            node.Messages.Should().NotContain(message => message.Contains(job.Token, StringComparison.Ordinal));

            using var withoutToken = await client.GetAsync(WorkerProtocol.SourcePath(job.JobId), Ct);
            withoutToken.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await transcoder.StopTranscodeSessionAsync(key);
        }
    }
}
