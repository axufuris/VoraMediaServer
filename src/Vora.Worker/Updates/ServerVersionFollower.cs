using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Vora.Transcoding.Updates;

namespace Vora.Worker.Updates;

internal enum FollowOutcome
{
    Off,
    NotARelease,
    TriedRecently,
    Unavailable,
    Refused,
    Started
}

internal sealed record FollowSettings(bool Enabled, Uri Source, string UpdatesFolder, string UpdateService, string PublicKey)
{
    public const string FollowKey = "Vora:FollowServerVersion";
    public const string SourceKey = "Vora:UpdateSource";
    public static readonly Uri DefaultSource = new("https://github.com/axufuris/VoraMediaServer/releases/download/");

    public static FollowSettings Read(IConfiguration configuration, string updatesFolder, string updateService) => new(
        !string.Equals(configuration[FollowKey]?.Trim(), "false", StringComparison.OrdinalIgnoreCase),
        SourceFrom(configuration[SourceKey]),
        updatesFolder,
        updateService,
        UpdateSignature.VoraPublicKey);

    private static Uri SourceFrom(string? text)
    {
        if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var source) || source.Scheme is not ("https" or "http")) return DefaultSource;
        return source.AbsoluteUri.EndsWith('/') ? source : new Uri(source.AbsoluteUri + "/");
    }
}

internal interface IUpdateServiceStarter
{
    void Start(string serviceName);
}

internal sealed class ServerVersionFollower(
    HttpClient http,
    FollowSettings settings,
    IUpdateServiceStarter starter,
    string runningVersion,
    TimeProvider clock,
    ILogger logger)
{
    public const string AttemptFileName = "follow.json";
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(30);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<FollowOutcome> FollowAsync(string serverVersion, CancellationToken cancellationToken)
    {
        if (!settings.Enabled)
        {
            logger.LogWarning("{Key} is false, so this worker does not install version {Version} itself.", FollowSettings.FollowKey, serverVersion);
            return FollowOutcome.Off;
        }
        if (ReleaseVersion.Parse(serverVersion) is null)
        {
            logger.LogWarning("The server's version {Version} is not a release, so there is no worker installer to match it.", serverVersion);
            return FollowOutcome.NotARelease;
        }
        if (LastAttempt() is { } attempt && attempt.Version == serverVersion && clock.GetUtcNow() - attempt.At < RetryAfter)
        {
            logger.LogWarning(
                "Installing worker {Version} was already tried at {At:u}; it is tried again from {Next:u}. The update's log is in {Folder}.",
                serverVersion, attempt.At, attempt.At + RetryAfter, settings.UpdatesFolder);
            return FollowOutcome.TriedRecently;
        }

        var request = new UpdateRequest(UpdateProducts.Worker, serverVersion);
        try
        {
            return await DownloadAndStartAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException
                                       || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Could not install worker {Version}: {Reason}", serverVersion, ex.Message);
            return FollowOutcome.Unavailable;
        }
    }

    private async Task<FollowOutcome> DownloadAndStartAsync(UpdateRequest request, CancellationToken cancellationToken)
    {
        var release = new Uri(settings.Source, $"v{request.Version}/");
        var manifestBytes = await DownloadSmallAsync(new Uri(release, request.ManifestName), cancellationToken);
        var signature = await DownloadSmallAsync(new Uri(release, request.SignatureName), cancellationToken);
        if (manifestBytes is null || signature is null) return FollowOutcome.Unavailable;

        var verdict = UpdateVerifier.Check(manifestBytes, signature, new UpdateTarget(UpdateProducts.Worker, runningVersion, request.Version), settings.PublicKey);
        if (verdict.Manifest is not { } manifest)
        {
            logger.LogError("The worker {Version} update from {Release} was refused: {Reason}", request.Version, release, verdict.Refusal);
            return FollowOutcome.Refused;
        }

        Directory.CreateDirectory(settings.UpdatesFolder);
        var installer = Path.Combine(settings.UpdatesFolder, manifest.File);
        var refusal = await UpdateDownloads.EnsureInstallerAsync(http, new Uri(release, manifest.File), manifest, installer, cancellationToken);
        if (refusal is not null)
        {
            logger.LogError("The worker {Version} installer was refused: {Reason}", request.Version, refusal);
            return FollowOutcome.Refused;
        }

        await UpdateDownloads.WriteRequestAsync(settings.UpdatesFolder, request, manifestBytes, signature, cancellationToken);
        await File.WriteAllBytesAsync(
            Path.Combine(settings.UpdatesFolder, AttemptFileName),
            JsonSerializer.SerializeToUtf8Bytes(new FollowAttempt(request.Version, clock.GetUtcNow()), Json),
            cancellationToken);

        starter.Start(settings.UpdateService);
        logger.LogWarning(
            "Installing worker {Version} to match the server; the worker starts again on that version in a minute or two. The update's log is in {Folder}.",
            request.Version, settings.UpdatesFolder);
        return FollowOutcome.Started;
    }

    private async Task<byte[]?> DownloadSmallAsync(Uri address, CancellationToken cancellationToken)
    {
        var fetched = await UpdateDownloads.SmallFileAsync(http, address, cancellationToken);
        if (fetched.Bytes is null)
        {
            logger.LogError(
                "{Address} answered {Status}: the release has no Windows worker installer, or it is not published yet.",
                address, (int)fetched.Status);
        }
        return fetched.Bytes;
    }

    private FollowAttempt? LastAttempt()
    {
        try
        {
            var bytes = File.ReadAllBytes(Path.Combine(settings.UpdatesFolder, AttemptFileName));
            return JsonSerializer.Deserialize<FollowAttempt>(bytes, Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private sealed record FollowAttempt(string Version, DateTimeOffset At);
}
