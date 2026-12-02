using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Settings;
using Vora.Application.Workers;
using Vora.Domain.Enums;
using Vora.Transcoding.Workers;

namespace Vora.Application.Tests.Workers;

public sealed class WorkerJobsTests : IDisposable
{
    private const string ServerVersionText = "1.4.0";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-worker-jobs-" + Guid.NewGuid().ToString("N"));
    private readonly string _transcode;
    private readonly string _source;
    private readonly WorkerRegistry _registry = new(ServerVersionText, TimeProvider.System, NullLogger<WorkerRegistry>.Instance);
    private readonly WorkerJobs _jobs;

    public WorkerJobsTests()
    {
        _transcode = Path.Combine(_root, "transcode");
        Directory.CreateDirectory(_transcode);
        _source = Path.Combine(_root, "movie.mkv");
        File.WriteAllBytes(_source, [1, 2, 3, 4]);
        _jobs = new WorkerJobs(_registry, NullLogger<WorkerJobs>.Instance);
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

    private sealed class Listener : IWorkerJobListener
    {
        public List<object> Heard { get; } = [];

        public void Started(JobStarted started) => Heard.Add(started);

        public void Progressed(JobProgress progress) => Heard.Add(progress);

        public void Exited(JobExited exited) => Heard.Add(exited);
    }

    private ConnectedWorker Connect(string connectionId, string name = "node-a")
    {
        var result = _registry.Register(connectionId, new WorkerRegistration(
            name,
            ServerVersionText,
            WorkerProtocol.Version,
            [],
            [new WorkerAccelerator(HardwareAccelerationType.Nvidia, "0", GpuVendor.Nvidia, true, false)],
            2,
            1,
            []), () => { });
        result.Accepted.Should().BeTrue();
        return _registry.Connected().Single(worker => worker.ConnectionId == connectionId);
    }

    private (WorkerJobSpec Spec, string Token, Listener Listener) Begin(ConnectedWorker worker, Guid? mediaItemId = null, int firstSegment = 0, WorkerSlot slot = WorkerSlot.Gpu)
    {
        var listener = new Listener();
        var spec = new WorkerJobSpec(Guid.NewGuid(), worker, slot, mediaItemId ?? Guid.NewGuid(), _transcode, _source, firstSegment, listener);
        var token = _jobs.Begin(spec);
        token.Should().NotBeNullOrWhiteSpace();
        return (spec, token ?? string.Empty, listener);
    }

    private Task<SegmentReceipt> UploadAsync(Guid jobId, string? token, string fileName, byte[] body) =>
        _jobs.ReceiveSegmentAsync(jobId, token, fileName, new MemoryStream(body), Ct);

    private static string Segment(WorkerJobSpec spec, int index) => $"{spec.MediaItemId}_{index}.ts";

    [Fact]
    public async Task A_segment_with_its_jobs_token_lands_under_its_name_in_the_transcode_folder()
    {
        var (spec, token, _) = Begin(Connect("c1"));

        (await UploadAsync(spec.JobId, token, Segment(spec, 3), [9, 8, 7])).Should().Be(SegmentReceipt.Stored);

        File.ReadAllBytes(Path.Combine(_transcode, Segment(spec, 3))).Should().Equal(9, 8, 7);
        Directory.EnumerateFiles(_transcode).Should().ContainSingle("the temporary file is renamed, not left behind");
    }

    [Fact]
    public async Task A_wrong_missing_or_other_jobs_token_is_refused_and_writes_nothing()
    {
        var worker = Connect("c1");
        var (spec, token, _) = Begin(worker);
        var (_, otherToken, _) = Begin(worker);

        (await UploadAsync(spec.JobId, null, Segment(spec, 0), [1])).Should().Be(SegmentReceipt.UnknownJob);
        (await UploadAsync(spec.JobId, "not-the-token", Segment(spec, 0), [1])).Should().Be(SegmentReceipt.UnknownJob);
        (await UploadAsync(spec.JobId, otherToken, Segment(spec, 0), [1])).Should().Be(SegmentReceipt.UnknownJob);
        (await UploadAsync(Guid.NewGuid(), token, Segment(spec, 0), [1])).Should().Be(SegmentReceipt.UnknownJob);
        _jobs.SourceFor(spec.JobId, otherToken).Should().BeNull();
        Directory.EnumerateFiles(_transcode).Should().BeEmpty();
    }

    [Fact]
    public async Task A_token_expires_with_its_job()
    {
        var (spec, token, _) = Begin(Connect("c1"));
        _jobs.SourceFor(spec.JobId, token).Should().Be(_source);

        _jobs.End(spec.JobId).Should().BeTrue();

        (await UploadAsync(spec.JobId, token, Segment(spec, 0), [1])).Should().Be(SegmentReceipt.UnknownJob);
        _jobs.SourceFor(spec.JobId, token).Should().BeNull();
        _jobs.End(spec.JobId).Should().BeFalse();
    }

    [Theory]
    [InlineData("{other}_0.ts")]
    [InlineData("{key}_0.m3u8")]
    [InlineData("{key}.m3u8")]
    [InlineData("{key}_01.ts")]
    [InlineData("{key}_-1.ts")]
    [InlineData("{key}_+1.ts")]
    [InlineData("{key}_1 .ts")]
    [InlineData("{key}_4.ts")]
    [InlineData("{key}_2147483648.ts")]
    [InlineData("{key}_.ts")]
    [InlineData("_ffmpeg_{key}.list")]
    [InlineData("..\\{key}_5.ts")]
    [InlineData("../{key}_5.ts")]
    [InlineData("sub/{key}_5.ts")]
    public async Task Only_a_segment_of_the_jobs_own_media_item_and_range_is_taken(string pattern)
    {
        var (spec, token, _) = Begin(Connect("c1"), firstSegment: 5);
        var name = pattern.Replace("{key}", spec.MediaItemId.ToString()).Replace("{other}", Guid.NewGuid().ToString());

        (await UploadAsync(spec.JobId, token, name, [1])).Should().Be(SegmentReceipt.BadName);
        Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Should().ContainSingle().Which.Should().Be(_source);
    }

    [Fact]
    public async Task A_short_last_segment_past_the_plan_is_taken_as_ffmpeg_writes_it_on_the_server_too()
    {
        var (spec, token, _) = Begin(Connect("c1"), firstSegment: 5);

        (await UploadAsync(spec.JobId, token, Segment(spec, 5), [1])).Should().Be(SegmentReceipt.Stored);
        (await UploadAsync(spec.JobId, token, Segment(spec, 30), [1])).Should().Be(SegmentReceipt.Stored);
    }

    [Fact]
    public async Task A_segment_is_whole_or_absent_while_it_is_being_received()
    {
        var (spec, token, _) = Begin(Connect("c1"));
        var body = new GatedStream([1, 2, 3], [4, 5, 6]);
        var final = Path.Combine(_transcode, Segment(spec, 0));

        var receiving = _jobs.ReceiveSegmentAsync(spec.JobId, token, Segment(spec, 0), body, Ct);
        await body.FirstHalfRead.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        File.Exists(final).Should().BeFalse();
        Directory.EnumerateFiles(_transcode).Should().ContainSingle().Which.Should().EndWith(".ts.tmp");

        body.Release();
        (await receiving).Should().Be(SegmentReceipt.Stored);
        File.ReadAllBytes(final).Should().Equal(1, 2, 3, 4, 5, 6);
        Directory.EnumerateFiles(_transcode).Should().ContainSingle();
    }

    [Fact]
    public async Task A_segment_still_arriving_when_its_job_ends_never_lands()
    {
        var (spec, token, _) = Begin(Connect("c1"));
        var body = new GatedStream([1, 2, 3], [4, 5, 6]);

        var receiving = _jobs.ReceiveSegmentAsync(spec.JobId, token, Segment(spec, 0), body, Ct);
        await body.FirstHalfRead.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        _jobs.End(spec.JobId);
        body.Release();

        (await receiving).Should().Be(SegmentReceipt.UnknownJob);
        Directory.EnumerateFiles(_transcode).Should().BeEmpty();
    }

    [Fact]
    public async Task A_segment_over_the_size_limit_is_refused_and_removed()
    {
        var jobs = new WorkerJobs(_registry, NullLogger<WorkerJobs>.Instance) { MaxSegmentBytes = 4 };
        var listener = new Listener();
        var spec = new WorkerJobSpec(Guid.NewGuid(), Connect("c1"), WorkerSlot.Gpu, Guid.NewGuid(), _transcode, _source, 0, listener);
        var token = jobs.Begin(spec);

        (await jobs.ReceiveSegmentAsync(spec.JobId, token, Segment(spec, 0), new MemoryStream([1, 2, 3, 4, 5]), Ct)).Should().Be(SegmentReceipt.TooLarge);
        (await jobs.ReceiveSegmentAsync(spec.JobId, token, Segment(spec, 1), new MemoryStream([1, 2, 3, 4]), Ct)).Should().Be(SegmentReceipt.Stored);

        Directory.EnumerateFiles(_transcode).Select(Path.GetFileName).Should().Equal(Segment(spec, 1));
    }

    [Fact]
    public void Only_a_connected_worker_gets_a_job()
    {
        var worker = Connect("c1");
        _registry.Disconnected("c1", null);

        _jobs.Begin(new WorkerJobSpec(Guid.NewGuid(), worker, WorkerSlot.Gpu, Guid.NewGuid(), _transcode, _source, 0, new Listener())).Should().BeNull();
        _jobs.Loads(Guid.Empty).Should().BeEmpty();
    }

    [Fact]
    public void Each_workers_gpu_and_cpu_jobs_are_counted_and_a_session_does_not_count_its_own()
    {
        var a = Connect("c1", "node-a");
        var b = Connect("c2", "node-b");
        var restarting = Guid.NewGuid();
        Begin(a, slot: WorkerSlot.Gpu);
        Begin(a, slot: WorkerSlot.Cpu);
        Begin(a, mediaItemId: restarting, slot: WorkerSlot.Gpu);
        Begin(b, slot: WorkerSlot.Cpu);

        _jobs.Loads(restarting).Should().BeEquivalentTo(new[] { new WorkerLoad("c1", 1, 1), new WorkerLoad("c2", 0, 1) });
        _jobs.Loads(Guid.Empty).Should().BeEquivalentTo(new[] { new WorkerLoad("c1", 2, 1), new WorkerLoad("c2", 0, 1) });
    }

    [Fact]
    public void A_worker_reports_only_on_its_own_jobs_and_an_exit_ends_the_job_once()
    {
        var (spec, token, listener) = Begin(Connect("c1"));
        Connect("c2", "node-b");
        var exited = new JobExited(spec.JobId, 0, string.Empty, false, false);

        _jobs.Started("c2", new JobStarted(spec.JobId, ["-i", "x"], null, false));
        _jobs.Exited("c2", exited);
        listener.Heard.Should().BeEmpty();

        _jobs.Started("c1", new JobStarted(spec.JobId, ["-i", "x"], null, false));
        _jobs.Progressed("c1", new JobProgress(spec.JobId, 48, 2));
        _jobs.Exited("c1", exited);
        _jobs.Exited("c1", exited);
        _jobs.Progressed("c1", new JobProgress(spec.JobId, 1, 1));

        listener.Heard.Should().HaveCount(3);
        listener.Heard[2].Should().Be(exited);
        _jobs.SourceFor(spec.JobId, token).Should().BeNull();
    }

    [Fact]
    public async Task A_worker_that_leaves_hands_back_each_of_its_jobs_and_their_tokens_stop_working()
    {
        var a = Connect("c1", "node-a");
        var b = Connect("c2", "node-b");
        var first = Begin(a);
        var second = Begin(a, slot: WorkerSlot.Cpu);
        var elsewhere = Begin(b);

        _registry.Disconnected("c1", null);
        _jobs.WorkerLeft("c1", "the transcode worker disconnected");

        foreach (var (spec, token, listener) in new[] { first, second })
        {
            listener.Heard.Should().ContainSingle().Which.Should().Be(JobExited.HandBack(spec.JobId, "the transcode worker disconnected"));
            (await UploadAsync(spec.JobId, token, Segment(spec, 0), [1])).Should().Be(SegmentReceipt.UnknownJob);
        }
        elsewhere.Listener.Heard.Should().BeEmpty();
        (await UploadAsync(elsewhere.Spec.JobId, elsewhere.Token, Segment(elsewhere.Spec, 0), [1])).Should().Be(SegmentReceipt.Stored);
        _jobs.Loads(Guid.Empty).Should().BeEquivalentTo(new[] { new WorkerLoad("c2", 1, 0) });

        _jobs.WorkerLeft("c1", "again");
        first.Listener.Heard.Should().ContainSingle();
    }

    [Fact]
    public void The_source_is_the_sessions_own_file_and_only_with_the_token()
    {
        var (spec, token, _) = Begin(Connect("c1"));

        _jobs.SourceFor(spec.JobId, token).Should().Be(_source);
        _jobs.SourceFor(spec.JobId, token + "x").Should().BeNull();
        _jobs.SourceFor(spec.JobId, " ").Should().BeNull();
    }

    private sealed class GatedStream(byte[] first, byte[] second) : Stream
    {
        private readonly TaskCompletionSource _firstHalfRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        public Task FirstHalfRead => _firstHalfRead.Task;

        public void Release() => _release.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            switch (_reads++)
            {
                case 0:
                    first.CopyTo(buffer);
                    return first.Length;
                case 1:
                    _firstHalfRead.TrySetResult();
                    await _release.Task.WaitAsync(cancellationToken);
                    second.CopyTo(buffer);
                    return second.Length;
                default:
                    return 0;
            }
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
