using Microsoft.Extensions.Logging;

namespace Vora.Application.Iptv;

public interface ILiveInputResolver
{
    Task<LiveInput> ResolveAsync(IptvUpstream upstream, CancellationToken cancellationToken = default);
}

public sealed class LiveInputResolver : ILiveInputResolver
{
    private const int MaxPlaylistCharacters = 1_000_000;
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(10);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<LiveInputResolver> _logger;

    public LiveInputResolver(IHttpClientFactory httpClientFactory, ILogger<LiveInputResolver> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<LiveInput> ResolveAsync(IptvUpstream upstream, CancellationToken cancellationToken = default)
    {
        var hls = IsHlsAddress(upstream.Url);
        var asGiven = new LiveInput(upstream.Url, Hls: hls);
        if (!hls) return asGiven;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(FetchTimeout);
        try
        {
            var client = _httpClientFactory.CreateClient(IptvManager.HttpClientName);
            using var request = upstream.Policy.Get(upstream.Url);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode) return asGiven;

            var address = response.RequestMessage?.RequestUri ?? new Uri(upstream.Url);
            var playlist = await ReadPlaylistAsync(response, timeout.Token);
            if (HlsMasterPlaylist.SeparateAudio(playlist, address) is not { } separate) return asGiven;

            _logger.LogInformation("The channel's HLS stream carries its audio in a playlist of its own; FFmpeg reads the video and the audio as two inputs.");
            return separate;
        }
        catch (Exception ex) when ((ex is HttpRequestException or OperationCanceledException or UriFormatException or InvalidOperationException) && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug("Could not read the channel's HLS playlist ({Error}); FFmpeg reads it as given.", ex.GetType().Name);
            return asGiven;
        }
    }

    internal static bool IsHlsAddress(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        return uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> ReadPlaylistAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var buffer = new char[MaxPlaylistCharacters];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = await reader.ReadAsync(buffer.AsMemory(total), cancellationToken)) > 0)
        {
            total += read;
        }
        return new string(buffer, 0, total);
    }
}
