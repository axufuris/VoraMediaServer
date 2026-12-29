using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vora.Transcoding.Updates;

namespace Vora.Application.Updates;

public sealed class ServerUpdateChecker(
    IHttpClientFactory httpFactory,
    ServerInstall install,
    RunningServerVersion running,
    ServerUpdateState state,
    TimeProvider clock,
    ILogger<ServerUpdateChecker> logger)
{
    public const string HttpClientName = "VoraUpdates";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public async Task<UpdateCheck> CheckAsync(CancellationToken cancellationToken)
    {
        var previous = state.LastCheck;
        UpdateCheck check;
        try
        {
            check = await AskAsync(previous, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException
                                       || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Checking for a Vora update failed: {Reason}", ex.Message);
            check = new UpdateCheck(clock.GetUtcNow(), previous?.Found, "Vora could not reach GitHub to check for an update.", previous?.ETag);
        }
        state.Record(check);
        return check;
    }

    public async Task<PublishedRelease?> NewerReleaseAsync(CancellationToken cancellationToken)
    {
        var current = ReleaseVersion.Parse(running.Version);
        if (current is null) return null;

        var http = httpFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, install.LatestRelease);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) return null;

        var release = await response.Content.ReadFromJsonAsync<LatestRelease>(Json, cancellationToken);
        var tag = release?.TagName?.Trim() ?? string.Empty;
        var version = tag.StartsWith('v') ? tag[1..] : tag;
        var latest = ReleaseVersion.Parse(version);
        if (release is null || latest is null || release.Draft || release.Prerelease || latest <= current) return null;
        return new PublishedRelease(version, ReleasePage(release));
    }

    private static string? ReleasePage(LatestRelease release) =>
        Uri.TryCreate(release.HtmlUrl, UriKind.Absolute, out var html) && html.Scheme == Uri.UriSchemeHttps
            ? html.AbsoluteUri
            : null;

    private async Task<UpdateCheck> AskAsync(UpdateCheck? previous, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var current = ReleaseVersion.Parse(running.Version);
        if (current is null)
        {
            return new UpdateCheck(now, null, $"This server runs {running.Version}, which is not a release, so it is not updated.", null);
        }

        var http = httpFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, install.LatestRelease);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        if (previous?.ETag is { } etag) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotModified && previous is not null) return previous with { At = now };
        if (!response.IsSuccessStatusCode)
        {
            return new UpdateCheck(now, null, $"GitHub answered {(int)response.StatusCode} when Vora checked for an update.", null);
        }

        var newTag = response.Headers.ETag?.ToString();
        var release = await response.Content.ReadFromJsonAsync<LatestRelease>(Json, cancellationToken);
        var tag = release?.TagName?.Trim() ?? string.Empty;
        var version = tag.StartsWith('v') ? tag[1..] : tag;
        var latest = ReleaseVersion.Parse(version);
        if (release is null || latest is null || release.Draft || release.Prerelease || latest <= current)
        {
            return new UpdateCheck(now, null, null, newTag);
        }

        var wanted = new UpdateRequest(UpdateProducts.Server, version);
        var files = install.ReleaseFiles(version);
        var manifest = await UpdateDownloads.SmallFileAsync(http, new Uri(files, wanted.ManifestName), cancellationToken);
        var signature = await UpdateDownloads.SmallFileAsync(http, new Uri(files, wanted.SignatureName), cancellationToken);
        if (manifest.Bytes is null || signature.Bytes is null)
        {
            return new UpdateCheck(now, null, $"Vora {version} is out, but its Windows installer is not published yet.", newTag);
        }

        var verdict = UpdateVerifier.Check(manifest.Bytes, signature.Bytes, new UpdateTarget(UpdateProducts.Server, running.Version), install.PublicKey);
        if (verdict.Manifest is not { } verified)
        {
            logger.LogError("The Vora {Version} update was refused: {Reason}", version, verdict.Refusal);
            return new UpdateCheck(now, null, $"Vora {version} was found but refused: {verdict.Refusal}", newTag);
        }

        return new UpdateCheck(now, new FoundUpdate(version, ReleasePage(release), verified, manifest.Bytes, signature.Bytes), null, newTag);
    }

    public sealed record PublishedRelease(string Version, string? ReleasePage);

    private sealed record LatestRelease(string? TagName, string? HtmlUrl, bool Draft, bool Prerelease);
}
