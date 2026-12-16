using System.Globalization;
using Vora.Transcoding.Updates;

namespace Vora.Updater;

internal sealed class UpdateRun(UpdaterOptions options, IInstallerLauncher launcher, UpdaterLog log, TimeProvider clock)
{
    public const int Started = 0;
    public const int Refused = 1;
    public const string InstallLogName = "install.log";

    private const int MaxSmallFileBytes = 64 * 1024;
    private const int CopyBufferBytes = 1024 * 1024;

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await RunCheckedAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refuse($"The update stopped: {ex.Message}");
        }
    }

    private async Task<int> RunCheckedAsync(CancellationToken cancellationToken)
    {
        var request = TakeRequest();
        if (request is null) return Refused;
        if (!string.Equals(request.Product, options.Product, StringComparison.Ordinal))
        {
            return Refuse($"The request is for the {request.Product}; this updater installs the {options.Product}.");
        }

        SecureFolder.Create(options.WorkRoot, options.SecureWorkFolders);
        var work = Path.Combine(options.WorkRoot, $"{clock.GetUtcNow().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}-{request.Version}");
        SecureFolder.Create(work, options.SecureWorkFolders);
        log.Write($"Checking the {request.Product} update to {request.Version} in {work}.");

        var manifestBytes = await CopySmallFileAsync(request.ManifestName, work, cancellationToken);
        var signature = await CopySmallFileAsync(request.SignatureName, work, cancellationToken);
        if (manifestBytes is null || signature is null) return Refused;

        var target = new UpdateTarget(
            options.Product,
            options.RunningVersion,
            options.Product == UpdateProducts.Worker ? request.Version : null);
        var verdict = UpdateVerifier.Check(manifestBytes, signature, target, options.PublicKey);
        if (verdict.Manifest is not { } manifest) return Refuse(verdict.Refusal ?? "The manifest was refused.");
        if (!string.Equals(manifest.Version, request.Version, StringComparison.Ordinal))
        {
            return Refuse($"The manifest is version {manifest.Version}, not {request.Version} as asked.");
        }

        var installer = Path.Combine(work, manifest.File);
        if (!await CopyInstallerAsync(manifest, installer, cancellationToken)) return Refused;
        var fileRefusal = await UpdateVerifier.WhyFileRefusedAsync(installer, manifest, cancellationToken);
        if (fileRefusal is not null) return Refuse(fileRefusal);

        var installLog = Path.Combine(work, InstallLogName);
        launcher.Launch(installer, installLog);
        log.Write($"Started {manifest.File}; its log is {installLog}.");
        PruneOldRuns(work);
        return Started;
    }

    private UpdateRequest? TakeRequest()
    {
        var path = Path.Combine(options.UpdatesFolder, UpdateRequest.FileName);
        byte[] bytes;
        try
        {
            bytes = ReadLimited(path, MaxSmallFileBytes);
            File.Delete(path);
        }
        catch (FileNotFoundException)
        {
            Refuse($"There is no {UpdateRequest.FileName} in {options.UpdatesFolder}.");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Refuse($"Could not read {path}: {ex.Message}");
            return null;
        }

        var request = UpdateRequest.Parse(bytes);
        if (request is null) Refuse($"{path} is not an update request.");
        return request;
    }

    private async Task<byte[]?> CopySmallFileAsync(string name, string work, CancellationToken cancellationToken)
    {
        var source = Path.Combine(options.UpdatesFolder, name);
        byte[] bytes;
        try
        {
            bytes = ReadLimited(source, MaxSmallFileBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Refuse($"Could not read {source}: {ex.Message}");
            return null;
        }
        await File.WriteAllBytesAsync(Path.Combine(work, name), bytes, cancellationToken);
        return bytes;
    }

    private async Task<bool> CopyInstallerAsync(UpdateManifest manifest, string destination, CancellationToken cancellationToken)
    {
        var source = Path.Combine(options.UpdatesFolder, manifest.File);
        try
        {
            await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferBytes, useAsync: true);
            await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferBytes, useAsync: true);
            var buffer = new byte[CopyBufferBytes];
            long copied = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                copied += read;
                if (copied > manifest.Size)
                {
                    Refuse($"{source} is larger than the {manifest.Size} bytes the manifest gives.");
                    return false;
                }
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Refuse($"Could not copy {source}: {ex.Message}");
            return false;
        }
    }

    private static byte[] ReadLimited(string path, int limit)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > limit) throw new IOException($"{path} is larger than {limit} bytes.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private void PruneOldRuns(string current)
    {
        try
        {
            var older = new DirectoryInfo(options.WorkRoot).GetDirectories()
                .Where(folder => !string.Equals(folder.FullName, Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(folder => folder.Name, StringComparer.Ordinal)
                .ToList();
            foreach (var folder in older.Skip(UpdaterOptions.KeptRuns - 1)) folder.Delete(recursive: true);
            foreach (var installer in older.Take(UpdaterOptions.KeptRuns - 1).SelectMany(folder => folder.GetFiles("*.exe"))) installer.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not remove an older update folder: {ex.Message}");
        }
    }

    private int Refuse(string reason)
    {
        log.Write($"Refused: {reason}");
        return Refused;
    }
}
