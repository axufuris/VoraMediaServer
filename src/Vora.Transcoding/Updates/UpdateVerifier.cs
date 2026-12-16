using System.Security.Cryptography;

namespace Vora.Transcoding.Updates;

public sealed record UpdateTarget(string Product, string RunningVersion, string? RequiredVersion = null);

public sealed record UpdateVerdict(UpdateManifest? Manifest, string? Refusal)
{
    public static UpdateVerdict Refuse(string reason) => new(null, reason);
}

public static class UpdateVerifier
{
    public static UpdateVerdict Check(ReadOnlySpan<byte> manifestJson, ReadOnlySpan<byte> signature, UpdateTarget target, string publicKeyPem)
    {
        if (!UpdateSignature.IsValid(manifestJson, signature, publicKeyPem))
        {
            return UpdateVerdict.Refuse("The manifest's signature does not match Vora's update key.");
        }
        var manifest = UpdateManifest.Parse(manifestJson);
        if (manifest is null) return UpdateVerdict.Refuse("The signed manifest is not a complete update manifest.");
        var refusal = WhyRefused(manifest, target);
        return refusal is null ? new UpdateVerdict(manifest, null) : UpdateVerdict.Refuse(refusal);
    }

    public static string? WhyRefused(UpdateManifest manifest, UpdateTarget target)
    {
        if (!string.Equals(manifest.Product, target.Product, StringComparison.Ordinal))
        {
            return $"The manifest is for the {manifest.Product}, not the {target.Product}.";
        }
        var version = ReleaseVersion.Parse(manifest.Version);
        if (version is null) return $"The manifest's version {manifest.Version} is not a release version.";

        var installer = UpdateProducts.InstallerName(target.Product, manifest.Version);
        if (!string.Equals(manifest.File, installer, StringComparison.Ordinal))
        {
            return $"The manifest names {manifest.File}, not {installer}.";
        }

        if (target.RequiredVersion is { } required)
        {
            return string.Equals(manifest.Version, required, StringComparison.Ordinal)
                ? null
                : $"The manifest is version {manifest.Version}, not {required} as asked.";
        }

        var running = ReleaseVersion.Parse(target.RunningVersion);
        if (running is null) return $"This install is version {target.RunningVersion}, not a release, so it is not updated.";
        if (version <= running) return $"Version {manifest.Version} is not newer than the installed {target.RunningVersion}.";
        if (manifest.MinFrom is null) return null;

        var minFrom = ReleaseVersion.Parse(manifest.MinFrom);
        if (minFrom is null) return $"The manifest's minFrom {manifest.MinFrom} is not a release version.";
        return running < minFrom
            ? $"Version {manifest.Version} installs only over {manifest.MinFrom} or later; install {manifest.MinFrom} first."
            : null;
    }

    public static async Task<string?> WhyFileRefusedAsync(string path, UpdateManifest manifest, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(path);
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length != manifest.Size) return $"{name} is {file.Length} bytes, not the {manifest.Size} the manifest gives.";
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
        return string.Equals(hash, manifest.Sha256, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"The SHA-256 of {name} does not match the manifest.";
    }
}
