extern alias worker;

using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Application.Workers;
using Vora.Domain.Entities.Settings;
using Vora.Transcoding.Workers;
using worker::Vora.Worker.Jobs;
using static Vora.Api.Tests.Workers.WorkerTestKit;

namespace Vora.Api.Tests.Workers;

public sealed class WorkerListeningEndToEndTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>, IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-listening-").FullName;
    private readonly CapturedLogs _logs = new();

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

    private sealed class Speech(Func<StartListening, string, string, CancellationToken, Task<byte[]>> listen) : ISpeechProcess
    {
        public List<(byte[] Model, byte[] Sound, string? Language)> Heard { get; } = [];

        public async Task<string> ListenAsync(StartListening job, string modelPath, string soundPath, string folder, CancellationToken cancellationToken)
        {
            Heard.Add((await File.ReadAllBytesAsync(modelPath, cancellationToken), await File.ReadAllBytesAsync(soundPath, cancellationToken), job.Language));
            var words = Path.Combine(folder, "words.json");
            await File.WriteAllBytesAsync(words, await listen(job, modelPath, soundPath, cancellationToken), cancellationToken);
            return words;
        }
    }

    private WebApplicationFactory<Program> Host() =>
        factory.WithWorkers(JoinToken, logs: _logs, dispatch: true, settings: new ServerSetting { TranscoderTempDirectory = Path.Combine(_root, "transcode") });

    private TestWorker Worker(WebApplicationFactory<Program> host, ISpeechProcess? speech) => new(
        "node-a",
        host.Server.BaseAddress,
        () => Link(host, JoinToken),
        () => new HttpClient(host.Server.CreateHandler()) { BaseAddress = host.Server.BaseAddress },
        0,
        Path.Combine(_root, "worker"),
        [],
        speech: speech);

    private ListeningWork Work(byte[] sound, byte[] model, string? sha256 = null)
    {
        var soundPath = Path.Combine(_root, "sound.wav");
        var modelPath = Path.Combine(_root, "model.bin");
        File.WriteAllBytes(soundPath, sound);
        File.WriteAllBytes(modelPath, model);
        return new ListeningWork(soundPath, 610, modelPath, new SpeechModelFile("model.bin", model.Length, sha256 ?? Convert.ToHexStringLower(SHA256.HashData(model)), "base"), "en");
    }

    private static Task RegisteredAsync(WebApplicationFactory<Program> host, TestWorker node) =>
        EventuallyAsync(() => Task.FromResult(host.Services.GetRequiredService<IWorkerRegistry>().Connected().Count == 1), $"{node.Name} to register", () => string.Join('\n', node.Messages));

    [Fact]
    public async Task A_worker_gets_the_sound_and_the_model_from_the_server_and_sends_the_words_back()
    {
        var speech = new Speech((_, _, _, _) => Task.FromResult<byte[]>([7, 8, 9]));
        await using var host = Host();
        await using var node = Worker(host, speech);
        await RegisteredAsync(host, node);
        var listening = host.Services.GetRequiredService<IWorkerListening>();

        listening.CanListen.Should().BeTrue();
        (await listening.ListenAsync(Work([1, 2], [3, 4, 5]), Ct)).Should().Equal(7, 8, 9);
        (await listening.ListenAsync(Work([6], [3, 4, 5]), Ct)).Should().Equal(7, 8, 9);

        speech.Heard.Select(heard => heard.Sound).Should().BeEquivalentTo([new byte[] { 1, 2 }, new byte[] { 6 }], options => options.WithStrictOrdering());
        speech.Heard.Should().OnlyContain(heard => heard.Model.SequenceEqual(new byte[] { 3, 4, 5 }) && heard.Language == "en");
        node.Messages.Count(message => message.StartsWith("Getting the speech model", StringComparison.Ordinal)).Should().Be(1);
        for (var wait = 0; wait < 100 && Directory.EnumerateFileSystemEntries(Path.Combine(_root, "worker", "jobs")).Any(); wait++) await Task.Delay(100, Ct);
        Directory.EnumerateFileSystemEntries(Path.Combine(_root, "worker", "jobs")).Should().BeEmpty();
    }

    [Fact]
    public async Task A_model_that_arrives_damaged_is_thrown_away_and_the_server_goes_on_without_that_worker()
    {
        var speech = new Speech((_, _, _, _) => Task.FromResult<byte[]>([1]));
        await using var host = Host();
        await using var node = Worker(host, speech);
        await RegisteredAsync(host, node);
        var listening = host.Services.GetRequiredService<IWorkerListening>();

        (await listening.ListenAsync(Work([1], [2], sha256: new string('0', 64)), Ct)).Should().BeNull();
        (await listening.ListenAsync(Work([1], [2]), Ct)).Should().BeNull("a worker that failed rests for a while");

        speech.Heard.Should().BeEmpty();
        Directory.EnumerateFiles(Path.Combine(_root, "worker", "models")).Should().BeEmpty();
        _logs.Entries.Select(entry => entry.Message).Should().Contain("Worker node-a couldn't listen to an audiobook: model.bin arrived damaged.");
    }

    [Fact]
    public async Task Turning_read_along_off_stops_the_worker()
    {
        var started = new TaskCompletionSource();
        var stopped = new TaskCompletionSource();
        var speech = new Speech(async (_, _, _, cancellationToken) =>
        {
            started.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            finally
            {
                stopped.SetResult();
            }
            return [];
        });
        await using var host = Host();
        await using var node = Worker(host, speech);
        await RegisteredAsync(host, node);
        using var turnedOff = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var listen = host.Services.GetRequiredService<IWorkerListening>().ListenAsync(Work([1], [2]), turnedOff.Token);
        await started.Task.WaitAsync(EventuallyLimit, Ct);
        await turnedOff.CancelAsync();

        await FluentActions.Awaiting(() => listen).Should().ThrowAsync<OperationCanceledException>();
        await stopped.Task.WaitAsync(EventuallyLimit, Ct);
    }

    [Fact]
    public async Task The_next_part_waits_while_the_worker_still_tidies_up_the_last_one()
    {
        var started = new TaskCompletionSource();
        var tidied = new TaskCompletionSource();
        var calls = 0;
        var speech = new Speech(async (_, _, _, cancellationToken) =>
        {
            if (Interlocked.Increment(ref calls) > 1) return [5];
            started.SetResult();
            await tidied.Task;
            cancellationToken.ThrowIfCancellationRequested();
            return [];
        });
        await using var host = Host();
        await using var node = Worker(host, speech);
        await RegisteredAsync(host, node);
        var listening = host.Services.GetRequiredService<IWorkerListening>();
        using var turnedOff = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var first = listening.ListenAsync(Work([1], [2]), turnedOff.Token);
        await started.Task.WaitAsync(EventuallyLimit, Ct);
        await turnedOff.CancelAsync();
        await FluentActions.Awaiting(() => first).Should().ThrowAsync<OperationCanceledException>();
        var second = listening.ListenAsync(Work([3], [2]), Ct);
        await Task.Delay(300, Ct);
        second.IsCompleted.Should().BeFalse();
        tidied.SetResult();

        (await second.WaitAsync(EventuallyLimit, Ct)).Should().Equal(5);
    }

    [Fact]
    public async Task A_worker_that_shuts_down_gives_the_part_back_at_once()
    {
        var started = new TaskCompletionSource();
        var speech = new Speech(async (_, _, _, cancellationToken) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        });
        await using var host = Host();
        await using var node = Worker(host, speech);
        await RegisteredAsync(host, node);

        var listen = host.Services.GetRequiredService<IWorkerListening>().ListenAsync(Work([1], [2]), Ct);
        await started.Task.WaitAsync(EventuallyLimit, Ct);
        await node.StopAsync();

        (await listen.WaitAsync(EventuallyLimit, Ct)).Should().BeNull();
    }

    [Fact]
    public async Task A_worker_without_the_speech_program_is_never_asked()
    {
        await using var host = Host();
        await using var node = Worker(host, speech: null);
        await RegisteredAsync(host, node);
        var listening = host.Services.GetRequiredService<IWorkerListening>();

        listening.CanListen.Should().BeFalse();
        (await listening.ListenAsync(Work([1], [2]), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task The_sound_the_model_and_the_words_need_the_jobs_own_token()
    {
        StartListening? sent = null;
        var answers = new List<HttpStatusCode>();
        await using var host = Host();
        using var client = host.CreateClient();
        var speech = new Speech(async (job, _, _, cancellationToken) =>
        {
            sent = job;
            foreach (var path in new[] { WorkerProtocol.SoundPath(job.JobId), WorkerProtocol.ModelPath(job.JobId) })
            {
                answers.Add(await AskAsync(client, HttpMethod.Get, path, "wrong", cancellationToken));
                answers.Add(await AskAsync(client, HttpMethod.Get, path, null, cancellationToken));
            }
            answers.Add(await AskAsync(client, HttpMethod.Put, WorkerProtocol.WordsPath(job.JobId), "wrong", cancellationToken));
            return [1];
        });
        await using var node = Worker(host, speech);
        await RegisteredAsync(host, node);

        (await host.Services.GetRequiredService<IWorkerListening>().ListenAsync(Work([1], [2]), Ct)).Should().Equal(1);

        answers.Should().HaveCount(5).And.OnlyContain(status => status == HttpStatusCode.NotFound);
        (await AskAsync(client, HttpMethod.Get, WorkerProtocol.SoundPath(sent!.JobId), sent.Token, Ct)).Should().Be(HttpStatusCode.NotFound, "the token is gone with the job");
        _logs.Entries.Should().NotContain(entry => entry.Message.Contains(sent.Token));
    }

    private static async Task<HttpStatusCode> AskAsync(HttpClient client, HttpMethod method, string path, string? token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        if (method == HttpMethod.Put) request.Content = new ByteArrayContent([1]);
        if (token is not null) request.Headers.Add(WorkerProtocol.JobTokenHeader, token);
        using var response = await client.SendAsync(request, cancellationToken);
        return response.StatusCode;
    }
}
