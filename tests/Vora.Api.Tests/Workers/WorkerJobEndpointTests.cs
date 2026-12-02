using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Application.Workers;
using Vora.Domain.Entities.Settings;
using Vora.Transcoding.Workers;
using static Vora.Api.Tests.Workers.WorkerTestKit;

namespace Vora.Api.Tests.Workers;

public sealed class WorkerJobEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-job-routes-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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

    private sealed class Ignored : IWorkerJobListener
    {
        public void Started(JobStarted started)
        {
        }

        public void Progressed(JobProgress progress)
        {
        }

        public void Exited(JobExited exited)
        {
        }
    }

    private static HttpRequestMessage WithToken(HttpMethod method, string path, string? token, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        if (token is not null) request.Headers.Add(WorkerProtocol.JobTokenHeader, token);
        return request;
    }

    [Fact]
    public async Task The_job_routes_take_only_the_jobs_own_segments_and_serve_only_its_source_with_its_token()
    {
        var transcode = Path.Combine(_root, "transcode");
        Directory.CreateDirectory(transcode);
        var source = Path.Combine(_root, "movie.mkv");
        File.WriteAllBytes(source, Enumerable.Range(0, 100).Select(value => (byte)value).ToArray());
        await using var host = factory.WithWorkers(JoinToken, dispatch: true, settings: new ServerSetting { TranscoderTempDirectory = transcode });
        await using var link = Link(host, JoinToken);
        await link.StartAsync(Ct);
        (await link.RegisterAsync(Registration(), Ct)).Accepted.Should().BeTrue();
        var jobs = host.Services.GetRequiredService<IWorkerJobs>();
        var worker = host.Services.GetRequiredService<IWorkerRegistry>().Connected().Single();
        var mediaItemId = Guid.NewGuid();
        var jobId = Guid.NewGuid();
        var token = jobs.Begin(new WorkerJobSpec(jobId, worker, WorkerSlot.Gpu, mediaItemId, transcode, source, 0, new Ignored()));
        token.Should().NotBeNull();
        using var client = host.CreateClient();

        var stored = await client.SendAsync(WithToken(HttpMethod.Put, WorkerProtocol.SegmentPath(jobId, $"{mediaItemId}_2.ts"), token, new ByteArrayContent([0x47, 1, 2])), Ct);
        var noToken = await client.SendAsync(WithToken(HttpMethod.Put, WorkerProtocol.SegmentPath(jobId, $"{mediaItemId}_3.ts"), null, new ByteArrayContent([1])), Ct);
        var otherItem = await client.SendAsync(WithToken(HttpMethod.Put, WorkerProtocol.SegmentPath(jobId, $"{Guid.NewGuid()}_3.ts"), token, new ByteArrayContent([1])), Ct);
        var playlist = await client.SendAsync(WithToken(HttpMethod.Put, WorkerProtocol.SegmentPath(jobId, $"{mediaItemId}.m3u8"), token, new ByteArrayContent([1])), Ct);
        var climbing = await client.SendAsync(WithToken(HttpMethod.Put, WorkerProtocol.SegmentPath(jobId, $"..%2F{mediaItemId}_3.ts"), token, new ByteArrayContent([1])), Ct);

        stored.StatusCode.Should().Be(HttpStatusCode.NoContent);
        File.ReadAllBytes(Path.Combine(transcode, $"{mediaItemId}_2.ts")).Should().Equal(0x47, 1, 2);
        noToken.StatusCode.Should().Be(HttpStatusCode.NotFound);
        otherItem.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        playlist.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        climbing.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.NotFound);
        Directory.EnumerateFiles(transcode).Should().ContainSingle();

        var range = WithToken(HttpMethod.Get, WorkerProtocol.SourcePath(jobId), token);
        range.Headers.Range = new RangeHeaderValue(10, 19);
        var part = await client.SendAsync(range, Ct);
        part.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        (await part.Content.ReadAsByteArrayAsync(Ct)).Should().Equal(Enumerable.Range(10, 10).Select(value => (byte)value));
        (await client.SendAsync(WithToken(HttpMethod.Get, WorkerProtocol.SourcePath(jobId), "wrong"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.SendAsync(WithToken(HttpMethod.Get, WorkerProtocol.SourcePath(jobId), null), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        jobs.End(jobId);
        (await client.SendAsync(WithToken(HttpMethod.Get, WorkerProtocol.SourcePath(jobId), token), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.SendAsync(WithToken(HttpMethod.Put, WorkerProtocol.SegmentPath(jobId, $"{mediaItemId}_3.ts"), token, new ByteArrayContent([1])), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_worker_that_disconnects_hands_back_its_jobs()
    {
        var exited = new TaskCompletionSource<JobExited>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = factory.WithWorkers(JoinToken, dispatch: true, settings: new ServerSetting { TranscoderTempDirectory = _root });
        await using var link = Link(host, JoinToken);
        await link.StartAsync(Ct);
        await link.RegisterAsync(Registration(), Ct);
        var jobs = host.Services.GetRequiredService<IWorkerJobs>();
        var worker = host.Services.GetRequiredService<IWorkerRegistry>().Connected().Single();
        var jobId = Guid.NewGuid();
        jobs.Begin(new WorkerJobSpec(jobId, worker, WorkerSlot.Gpu, Guid.NewGuid(), _root, _root, 0, new Listener(exited)));

        await link.StopAsync(Ct);

        (await exited.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct)).Should().Be(JobExited.HandBack(jobId, "the transcode worker disconnected"));
    }

    private sealed class Listener(TaskCompletionSource<JobExited> exited) : IWorkerJobListener
    {
        public void Started(JobStarted started)
        {
        }

        public void Progressed(JobProgress progress)
        {
        }

        public void Exited(JobExited message) => exited.TrySetResult(message);
    }
}
