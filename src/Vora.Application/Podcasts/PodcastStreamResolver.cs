using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using Vora.Application.Net;

namespace Vora.Application.Podcasts;

public interface IPodcastStreamResolver
{
    /// <summary>
    /// Where <paramref name="audioUrl"/>'s redirect chain ends: the address of
    /// the file itself, or null when the chain breaks, loops, runs too long or
    /// reaches an address the server may not fetch.
    /// </summary>
    Task<string?> ResolveAsync(string audioUrl, string? userAgent, CancellationToken cancellationToken);
}

// Feeds put an episode's audio behind a chain of tracking redirects. One show's
// goes podtrac -> pscrb.fm -> clrtpod.com -> mgln.ai -> arttrk.com ->
// prfx.byspotify.com -> traffic.libsyn.com -> the file. A browser with a
// tracker blocker breaks that chain part-way: uBlock Origin rewrites several of
// the hops, the media request fails at arttrk.com, and the episode never
// starts. The web player then asks the server where the chain ends and plays
// that address, which is the podcast host's own and isn't blocked.
//
// A tracker can also fail for everyone: arttrk.com answered every request with
// 503 on 2026-12-17. Each tracker carries the next address in its own path
// (arttrk.com/p/ADCT2/prfx.byspotify.com/e/...), so a hop that fails is skipped
// for the address it wraps (WrappedAddresses), checked like any other hop.
//
// The chain is walked by hand so every hop is checked like a feed address
// (PodcastAddressRules): a feed is written by whoever may add one, and must not
// be able to walk the server onto its own network. Each hop asks for the first
// byte only, as a player would, and the body is never read.
public class PodcastStreamResolver : IPodcastStreamResolver
{
    public const string HttpClientName = "PodcastStreamResolver";
    public const int MaxRedirects = 15;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan HopTimeout = TimeSpan.FromSeconds(6);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<PodcastStreamResolver> _logger;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _lookUpHost;

    public PodcastStreamResolver(IHttpClientFactory httpClientFactory, ILogger<PodcastStreamResolver> logger)
        : this(httpClientFactory, logger, Dns.GetHostAddressesAsync)
    {
    }

    internal PodcastStreamResolver(
        IHttpClientFactory httpClientFactory,
        ILogger<PodcastStreamResolver> logger,
        Func<string, CancellationToken, Task<IPAddress[]>> lookUpHost)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _lookUpHost = lookUpHost;
    }

    public async Task<string?> ResolveAsync(string audioUrl, string? userAgent, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(audioUrl, UriKind.Absolute, out var current)) return null;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(Timeout);
        var client = _httpClientFactory.CreateClient(HttpClientName);

        try
        {
            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                if (!await MayFetchAsync(current, cts.Token))
                {
                    _logger.LogWarning("Podcast audio not resolved: hop {Hop} goes to {Host}, which the server may not fetch", hop, current.Host);
                    return null;
                }

                var answer = await AskAsync(client, current, userAgent, cts.Token);
                if (answer.Next is { } next)
                {
                    current = next;
                    continue;
                }

                if (answer.Failure is null) return current.AbsoluteUri;

                if (await WrappedAddressAsync(current, cts.Token) is { } wrapped)
                {
                    _logger.LogInformation("Podcast audio: {Host} {Failure}, so the address it wraps on {Next} is tried instead", current.Host, answer.Failure, wrapped.Host);
                    current = wrapped;
                    continue;
                }

                _logger.LogWarning("Podcast audio not resolved: {Host} {Failure} after {Hops} redirects", current.Host, answer.Failure, hop);
                return null;
            }

            _logger.LogWarning("Podcast audio not resolved: more than {MaxRedirects} redirects", MaxRedirects);
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Podcast audio not resolved: {Host} had not answered when {Seconds} s ran out", current.Host, Timeout.TotalSeconds);
            return null;
        }
    }

    private sealed record HopAnswer(Uri? Next, string? Failure);

    private static async Task<HopAnswer> AskAsync(HttpClient client, Uri address, string? userAgent, CancellationToken cancellationToken)
    {
        using var hopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        hopCts.CancelAfter(HopTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Range = new RangeHeaderValue(0, 0);
            if (!string.IsNullOrWhiteSpace(userAgent)) request.Headers.TryAddWithoutValidation("User-Agent", userAgent);

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, hopCts.Token);

            if (SafeImageDownloader.IsRedirect(response.StatusCode) && response.Headers.Location is { } location)
            {
                return new HopAnswer(location.IsAbsoluteUri ? location : new Uri(address, location), null);
            }

            return response.IsSuccessStatusCode
                ? new HopAnswer(null, null)
                : new HopAnswer(null, $"answered {(int)response.StatusCode}");
        }
        catch (HttpRequestException ex)
        {
            return new HopAnswer(null, $"could not be reached ({ex.Message})");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new HopAnswer(null, $"did not answer within {HopTimeout.TotalSeconds} s");
        }
    }

    private async Task<Uri?> WrappedAddressAsync(Uri hop, CancellationToken cancellationToken)
    {
        foreach (var candidate in WrappedAddresses(hop))
        {
            if (await MayFetchAsync(candidate, cancellationToken)) return candidate;
        }

        return null;
    }

    internal static IEnumerable<Uri> WrappedAddresses(Uri hop)
    {
        var segments = hop.AbsolutePath.Split('/');
        for (var i = 1; i < segments.Length - 1; i++)
        {
            var scheme = hop.Scheme;
            var start = i;
            if (segments[i] is "http:" or "https:" && segments[i + 1].Length == 0)
            {
                scheme = segments[i][..^1];
                start = i + 2;
            }

            if (start >= segments.Length - 1 || !IsHostName(segments[start])) continue;

            var rest = string.Join('/', segments[start..]);
            if (Uri.TryCreate($"{scheme}://{rest}{hop.Query}", UriKind.Absolute, out var wrapped)) yield return wrapped;
        }
    }

    private static bool IsHostName(string segment)
    {
        var labels = segment.Split('.');
        if (labels.Length < 2) return false;

        var topLevel = labels[^1];
        if (topLevel.Length < 2 || !topLevel.All(char.IsAsciiLetter)) return false;

        return labels.All(label => label.Length > 0 && label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'));
    }

    private async Task<bool> MayFetchAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;

        IPAddress[] addresses;
        if (IPAddress.TryParse(uri.DnsSafeHost, out var literal))
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                addresses = await _lookUpHost(uri.DnsSafeHost, cancellationToken);
            }
            catch (System.Net.Sockets.SocketException)
            {
                return false;
            }
        }

        return addresses.Length > 0 && !addresses.Any(PodcastAddressRules.IsDisallowedAddress);
    }
}
