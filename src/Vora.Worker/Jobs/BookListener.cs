using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Vora.Transcoding.Speech;
using Vora.Transcoding.Workers;

namespace Vora.Worker.Jobs;

internal interface ISpeechProcess
{
    Task<string> ListenAsync(StartListening job, string modelPath, string soundPath, string folder, CancellationToken cancellationToken);
}

internal sealed class WhisperProcess(ILogger<WhisperProcess> logger) : ISpeechProcess
{
    public Task<string> ListenAsync(StartListening job, string modelPath, string soundPath, string folder, CancellationToken cancellationToken) =>
        SpeechTool.ListenAsync(modelPath, soundPath, job.Language, job.Model.TimingPreset, job.LengthSeconds, folder, logger, cancellationToken);
}

internal sealed class BookListener(JobRunnerSettings settings, ISpeechProcess speech, Func<HttpClient> openHttp, TimeSpan reportWithin, ILogger logger)
{
    private const string ModelsFolder = "models";
    private const string UnfinishedEnding = ".part";
    private const int BufferSize = 128 * 1024;

    private static readonly TimeSpan LongestSilence = TimeSpan.FromSeconds(60);

    private sealed class Listening(Guid jobId)
    {
        public Guid JobId { get; } = jobId;

        public CancellationTokenSource Stop { get; } = new();

        public string? WhyStopped { get; set; }

        public Task Completion { get; set; } = Task.CompletedTask;
    }

    private readonly Lock _gate = new();
    private Listening? _current;
    private bool _draining;
    private string? _checkedModel;

    public int Running
    {
        get
        {
            lock (_gate) return _current is null ? 0 : 1;
        }
    }

    public void Accept(StartListening job, IJobReports reports)
    {
        lock (_gate)
        {
            if (!_draining)
            {
                var earlier = _current;
                _ = earlier?.Stop.CancelAsync();
                var listening = new Listening(job.JobId);
                _current = listening;
                listening.Completion = Task.Run(async () =>
                {
                    if (earlier is not null) await earlier.Completion;
                    await RunAsync(listening, job, reports);
                });
                return;
            }
        }
        _ = ReportFailedAsync(reports, job.JobId, "this worker is shutting down");
    }

    public void Stop(Guid jobId)
    {
        lock (_gate)
        {
            if (_current?.JobId == jobId) _ = _current.Stop.CancelAsync();
        }
    }

    public Task HandBackAsync() => EndAsync("this worker is shutting down", drain: true);

    public Task AbandonAsync() => EndAsync(null, drain: false);

    private async Task EndAsync(string? why, bool drain)
    {
        Listening? ending;
        lock (_gate)
        {
            _draining |= drain;
            ending = _current;
            if (ending is not null)
            {
                ending.WhyStopped = why;
                _ = ending.Stop.CancelAsync();
            }
        }
        if (ending is null) return;
        try
        {
            await ending.Completion.WaitAsync(reportWithin * 2);
        }
        catch (TimeoutException)
        {
        }
    }

    private async Task RunAsync(Listening listening, StartListening job, IJobReports reports)
    {
        var folder = settings.JobDirectory(job.JobId);
        string? failure = null;
        try
        {
            logger.LogInformation("Listening to {Minutes:0} minutes of an audiobook for the server.", job.LengthSeconds / 60);
            await ListenAsync(job, folder, listening.Stop.Token);
            logger.LogInformation("Sent the words of {Minutes:0} minutes of an audiobook to the server.", job.LengthSeconds / 60);
        }
        catch (OperationCanceledException) when (listening.Stop.IsCancellationRequested)
        {
            failure = listening.WhyStopped;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not listen to an audiobook for the server.");
            failure = ex.Message;
        }
        finally
        {
            DeleteDirectory(folder);
            lock (_gate)
            {
                if (_current == listening) _current = null;
            }
        }
        if (failure is not null) await ReportFailedAsync(reports, job.JobId, failure);
    }

    private async Task ListenAsync(StartListening job, string folder, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        using var http = openHttp();
        var model = await ModelAsync(http, job, cancellationToken);
        var sound = Path.Combine(folder, "sound.wav");
        await FetchAsync(http, job, WorkerProtocol.SoundPath(job.JobId), sound, cancellationToken);
        var words = await speech.ListenAsync(job, model, sound, folder, cancellationToken);

        using var request = new HttpRequestMessage(HttpMethod.Put, settings.ServerAddress(WorkerProtocol.WordsPath(job.JobId)));
        request.Headers.Add(WorkerProtocol.JobTokenHeader, job.Token);
        request.Content = new StreamContent(new FileStream(words, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true));
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private async Task<string> ModelAsync(HttpClient http, StartListening job, CancellationToken cancellationToken)
    {
        var model = job.Model;
        if (model.FileName.Length == 0 || Path.GetFileName(model.FileName) != model.FileName || model.FileName.StartsWith('.')) throw new InvalidDataException("The speech model's file name is not one this worker writes.");

        var folder = Path.Combine(settings.TempDirectory, ModelsFolder);
        var path = Path.Combine(folder, model.FileName);
        if (_checkedModel == model.Sha256 && SizeOf(path) == model.SizeBytes) return path;

        Directory.CreateDirectory(folder);
        if (SizeOf(path) != model.SizeBytes || await HashAsync(path, cancellationToken) != model.Sha256)
        {
            foreach (var old in Directory.EnumerateFiles(folder)) File.Delete(old);
            logger.LogInformation("Getting the speech model {File} ({Size:N0} bytes) from the server.", model.FileName, model.SizeBytes);
            await FetchAsync(http, job, WorkerProtocol.ModelPath(job.JobId), path + UnfinishedEnding, cancellationToken);
            if (await HashAsync(path + UnfinishedEnding, cancellationToken) != model.Sha256)
            {
                File.Delete(path + UnfinishedEnding);
                throw new InvalidDataException($"{model.FileName} arrived damaged.");
            }
            File.Move(path + UnfinishedEnding, path, overwrite: true);
        }
        _checkedModel = model.Sha256;
        return path;
    }

    private async Task FetchAsync(HttpClient http, StartListening job, string address, string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, settings.ServerAddress(address));
        request.Headers.Add(WorkerProtocol.JobTokenHeader, job.Token);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var buffer = new byte[BufferSize];
        while (true)
        {
            silence.CancelAfter(LongestSilence);
            int read;
            try
            {
                read = await content.ReadAsync(buffer, silence.Token);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new IOException("The server stopped sending.", ex);
            }
            if (read == 0) return;
            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
    }

    private async Task ReportFailedAsync(IJobReports reports, Guid jobId, string reason)
    {
        using var timeout = new CancellationTokenSource(reportWithin);
        try
        {
            await reports.ListeningFailedAsync(new ListeningFailed(jobId, reason), timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogDebug("Could not report job {JobId} to the server: {Reason}", jobId, ex.Message);
        }
    }

    private static long? SizeOf(string path) => File.Exists(path) ? new FileInfo(path).Length : null;

    private static async Task<string> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken));
    }

    private static void DeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
