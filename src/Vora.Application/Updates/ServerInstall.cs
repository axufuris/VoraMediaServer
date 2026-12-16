using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Vora.Transcoding.Updates;

namespace Vora.Application.Updates;

public sealed partial record ServerInstall(bool CanUpdate, bool BundledDatabase, string UpdatesFolder, string Repository, string PublicKey)
{
    public const string WindowsInstaller = "WindowsInstaller";
    public const string DefaultRepository = "axufuris/VoraMediaServer";
    public const string RepositoryKey = "Vora:UpdateRepository";

    public static ServerInstall Read(IConfiguration configuration, bool windows)
    {
        var install = configuration.GetSection("Vora:Install");
        var updates = install["UpdatesFolder"]?.Trim() ?? string.Empty;
        var installedByUs = string.Equals(install["Kind"]?.Trim(), WindowsInstaller, StringComparison.Ordinal);
        var repository = configuration[RepositoryKey]?.Trim();
        return new ServerInstall(
            windows && installedByUs && Path.IsPathFullyQualified(updates),
            string.Equals(install["Database"]?.Trim(), "Bundled", StringComparison.Ordinal),
            updates,
            repository is { } named && RepositoryName().IsMatch(named) ? named : DefaultRepository,
            UpdateSignature.VoraPublicKey);
    }

    public Uri LatestRelease => new($"https://api.github.com/repos/{Repository}/releases/latest");

    public Uri ReleaseFiles(string version) => new($"https://github.com/{Repository}/releases/download/v{version}/");

    public string ReleasePage(string version) => $"https://github.com/{Repository}/releases/tag/v{version}";

    [GeneratedRegex(@"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$")]
    private static partial Regex RepositoryName();
}

public sealed record RunningServerVersion(string Version);
