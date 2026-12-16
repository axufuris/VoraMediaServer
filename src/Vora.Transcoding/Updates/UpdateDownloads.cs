using System.Net;

namespace Vora.Transcoding.Updates;

public sealed record FetchedFile(HttpStatusCode Status, byte[]? Bytes);

public static class UpdateDownloads
{
    public const int MaxSmallFileBytes = 64 * 1024;
    public const long MaxInstallerBytes = 1024L * 1024 * 1024;

    private const int CopyBufferBytes = 1024 * 1024;

    public static async Task<FetchedFile> SmallFileAsync(HttpClient http, Uri address, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode) return new FetchedFile(response.StatusCode, null);
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var copy = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (copy.Length + read > MaxSmallFileBytes) throw new InvalidOperationException($"{address} is larger than {MaxSmallFileBytes} bytes.");
            copy.Write(buffer, 0, read);
        }
        return new FetchedFile(response.StatusCode, copy.ToArray());
    }

    public static async Task<string?> InstallerAsync(HttpClient http, Uri address, UpdateManifest manifest, string destination, CancellationToken cancellationToken)
    {
        if (manifest.Size > MaxInstallerBytes) return $"the manifest gives {manifest.Size} bytes, more than an installer can be.";
        var partial = destination + ".part";
        using (var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            if (response.StatusCode != HttpStatusCode.OK) return $"{address} answered {(int)response.StatusCode}.";
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferBytes, useAsync: true);
            var buffer = new byte[CopyBufferBytes];
            long copied = 0;
            int read;
            while ((read = await body.ReadAsync(buffer, cancellationToken)) > 0)
            {
                copied += read;
                if (copied > manifest.Size) break;
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
            if (copied > manifest.Size)
            {
                await output.DisposeAsync();
                File.Delete(partial);
                return $"{address} is larger than the {manifest.Size} bytes the manifest gives.";
            }
        }

        var refusal = await UpdateVerifier.WhyFileRefusedAsync(partial, manifest, cancellationToken);
        if (refusal is not null)
        {
            File.Delete(partial);
            return refusal;
        }
        File.Move(partial, destination, overwrite: true);
        return null;
    }

    public static async Task<string?> EnsureInstallerAsync(HttpClient http, Uri address, UpdateManifest manifest, string destination, CancellationToken cancellationToken)
    {
        if (File.Exists(destination) && await UpdateVerifier.WhyFileRefusedAsync(destination, manifest, cancellationToken) is null) return null;
        return await InstallerAsync(http, address, manifest, destination, cancellationToken);
    }

    public static async Task WriteRequestAsync(string updatesFolder, UpdateRequest request, byte[] manifest, byte[] signature, CancellationToken cancellationToken)
    {
        await File.WriteAllBytesAsync(Path.Combine(updatesFolder, request.ManifestName), manifest, cancellationToken);
        await File.WriteAllBytesAsync(Path.Combine(updatesFolder, request.SignatureName), signature, cancellationToken);
        await File.WriteAllBytesAsync(Path.Combine(updatesFolder, UpdateRequest.FileName), request.ToJson(), cancellationToken);
    }
}
