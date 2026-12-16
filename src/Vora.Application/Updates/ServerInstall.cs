using Microsoft.Extensions.Configuration;
using Vora.Transcoding.Updates;

namespace Vora.Application.Updates;

public sealed record ServerInstall(bool CanUpdate, bool BundledDatabase, string UpdatesFolder, Uri LatestRelease, Uri Source, string PublicKey)
{
    public const string WindowsInstaller = "WindowsInstaller";
    public const string SourceKey = "Vora:UpdateSource";
    public const string LatestReleaseKey = "Vora:UpdateLatestRelease";
    public static readonly Uri DefaultLatestRelease = new("https://api.github.com/repos/axufuris/VoraMediaServer/releases/latest");
    public static readonly Uri DefaultSource = new("https://github.com/axufuris/VoraMediaServer/releases/download/");

    public bool WindowsInstall { get; init; }

    public static ServerInstall Read(IConfiguration configuration, bool windows)
    {
        var install = configuration.GetSection("Vora:Install");
        var updates = install["UpdatesFolder"]?.Trim() ?? string.Empty;
        var installedByUs = string.Equals(install["Kind"]?.Trim(), WindowsInstaller, StringComparison.Ordinal);
        var source = AddressFrom(configuration[SourceKey]) ?? DefaultSource;
        return new ServerInstall(
            windows && installedByUs && Path.IsPathFullyQualified(updates),
            string.Equals(install["Database"]?.Trim(), "Bundled", StringComparison.Ordinal),
            updates,
            AddressFrom(configuration[LatestReleaseKey]) ?? DefaultLatestRelease,
            source.AbsoluteUri.EndsWith('/') ? source : new Uri(source.AbsoluteUri + "/"),
            UpdateSignature.VoraPublicKey)
        {
            WindowsInstall = windows && installedByUs
        };
    }

    public Uri ReleaseFiles(string version) => new(Source, $"v{version}/");

    private static Uri? AddressFrom(string? text) =>
        Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var address) && address.Scheme is "https" or "http" ? address : null;
}

public sealed record RunningServerVersion(string Version);
