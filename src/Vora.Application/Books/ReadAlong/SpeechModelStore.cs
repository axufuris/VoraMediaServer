using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Books.ReadAlong;

public interface ISpeechModelStore
{
    bool IsReady(SpeechModel model, string folder);
    bool Remove(SpeechModel model, string folder);
    Task<string> GetAsync(SpeechModel model, string folder, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
}

public sealed class SpeechModelException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class SpeechModelStore(IHttpClientFactory clients, ILogger<SpeechModelStore> logger) : ISpeechModelStore
{
    public const string ClientName = "SpeechModels";

    private const string CheckedEnding = ".checked";
    private const string UnfinishedEnding = ".part";
    private const long SpareBytes = 200 * 1024 * 1024;
    private const int BufferSize = 128 * 1024;

    private static readonly TimeSpan LongestSilence = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _busy = new(StringComparer.Ordinal);

    public bool IsReady(SpeechModel model, string folder)
    {
        var path = Path.Combine(folder, model.FileName);
        return File.Exists(path) && new FileInfo(path).Length == model.SizeBytes;
    }

    public bool Remove(SpeechModel model, string folder)
    {
        var path = Path.Combine(folder, model.FileName);
        var wasThere = File.Exists(path);
        foreach (var file in new[] { path, path + CheckedEnding, path + UnfinishedEnding })
        {
            if (File.Exists(file)) File.Delete(file);
        }
        return wasThere;
    }

    public async Task<string> GetAsync(SpeechModel model, string folder, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(folder, model.FileName);
        var gate = _busy.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(folder);
            if (IsReady(model, folder) && await IsIntactAsync(model, path, cancellationToken)) return path;

            await DownloadAsync(model, path + UnfinishedEnding, progress, cancellationToken);
            if (await HashAsync(path + UnfinishedEnding, cancellationToken) != model.Sha256)
            {
                File.Delete(path + UnfinishedEnding);
                throw new SpeechModelException($"The download of {model.FileName} was damaged, so it was thrown away.");
            }
            File.Move(path + UnfinishedEnding, path, overwrite: true);
            MarkChecked(path, model);
            logger.LogInformation("Downloaded the speech model {File} ({Size:N0} bytes).", model.FileName, model.SizeBytes);
            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new SpeechModelException(
                $"Vora couldn't get {model.FileName}. It can also be copied into {folder} by hand from {model.Address} (SHA-256 {model.Sha256}).", ex);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<bool> IsIntactAsync(SpeechModel model, string path, CancellationToken cancellationToken)
    {
        var stamp = Stamp(path, model);
        if (File.Exists(path + CheckedEnding) && await File.ReadAllTextAsync(path + CheckedEnding, cancellationToken) == stamp) return true;
        if (await HashAsync(path, cancellationToken) != model.Sha256)
        {
            logger.LogWarning("The speech model {File} isn't the one Vora expects, so it is downloaded again.", model.FileName);
            return false;
        }
        MarkChecked(path, model);
        return true;
    }

    private async Task DownloadAsync(SpeechModel model, string path, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        await using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, BufferSize, useAsync: true);
        if (file.Length > model.SizeBytes) file.SetLength(0);
        if (file.Length == model.SizeBytes) return;

        var free = new DriveInfo(Path.GetFullPath(path)).AvailableFreeSpace;
        if (free < model.SizeBytes - file.Length + SpareBytes)
        {
            throw new SpeechModelException($"There isn't enough free space for {model.FileName}. It needs {model.SizeBytes / 1_000_000} MB.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, model.Address);
        if (file.Length > 0) request.Headers.Range = new RangeHeaderValue(file.Length, null);
        using var response = await clients.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.From != file.Length) file.SetLength(0);
        file.Seek(0, SeekOrigin.End);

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
                throw new IOException("The download stopped.", ex);
            }
            if (read == 0) break;
            if (file.Position + read > model.SizeBytes) throw new IOException("The download is larger than expected.");
            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            progress?.Report((double)file.Position / model.SizeBytes);
        }
        if (file.Position < model.SizeBytes) throw new IOException("The download ended early.");
    }

    private static async Task<string> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken));
    }

    private static void MarkChecked(string path, SpeechModel model) => File.WriteAllText(path + CheckedEnding, Stamp(path, model));

    private static string Stamp(string path, SpeechModel model) => $"{model.Sha256} {File.GetLastWriteTimeUtc(path).Ticks}";
}
