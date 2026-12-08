using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Vora.Application.Devices;

namespace Vora.Application.Settings;

public sealed record Reachability(bool Reachable, string? Problem)
{
    public static readonly Reachability Answered = new(true, null);
}

public sealed class ReachabilityProbe(IHttpClientFactory httpClientFactory)
{
    public const string HttpClientName = "RemoteAccessProbe";

    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(2);
    private static readonly byte[] TailscaleIpv6Prefix = [0xfd, 0x7a, 0x11, 0x5c, 0xa1, 0xe0];

    public async Task<Reachability> CheckAsync(string url, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address))
        {
            return new Reachability(false, $"{url} isn't a web address.");
        }

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            client.Timeout = AnswerTimeout;
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            return Reachability.Answered;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var resolved = await LookUpAsync(address.IdnHost, ct);
            return new Reachability(false, Describe(ex, address.IdnHost, resolved));
        }
    }

    public static string Describe(Exception failure, string host, IReadOnlyCollection<IPAddress> resolved)
    {
        var tailscale = resolved.FirstOrDefault(IsTailscale);
        if (tailscale != null)
        {
            return $"{host} resolves to {tailscale} inside the server. That is a Tailscale address, which Vora's Docker container can't reach.";
        }

        if (failure is TaskCanceledException or TimeoutException)
        {
            return $"No answer within {AnswerTimeout.TotalSeconds:0} seconds.";
        }

        var socket = Find<SocketException>(failure);
        switch (socket?.SocketErrorCode)
        {
            case SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain:
                return $"{host} doesn't resolve to an address inside Vora's container.";
            case SocketError.ConnectionRefused:
                return resolved.Count > 0 ? $"{resolved.First()} refused the connection." : "The connection was refused.";
            case SocketError.NetworkUnreachable or SocketError.HostUnreachable:
                return resolved.Count > 0 ? $"Vora's container has no route to {resolved.First()}." : "Vora's container has no route to that address.";
            case SocketError.TimedOut:
                return $"No answer within {AnswerTimeout.TotalSeconds:0} seconds.";
        }

        if (Find<AuthenticationException>(failure) != null)
        {
            return "The secure (https) connection couldn't be set up.";
        }

        return failure.GetBaseException().Message;
    }

    public static bool IsTailscale(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetwork) return ClientAddress.IsVpn(address.ToString());
        return address.AddressFamily == AddressFamily.InterNetworkV6
            && address.GetAddressBytes().AsSpan(0, TailscaleIpv6Prefix.Length).SequenceEqual(TailscaleIpv6Prefix);
    }

    private static async Task<IReadOnlyCollection<IPAddress>> LookUpAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var literal)) return [literal];

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(LookupTimeout);
            return await Dns.GetHostAddressesAsync(host, timeout.Token);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return [];
        }
    }

    private static T? Find<T>(Exception failure) where T : Exception
    {
        for (Exception? current = failure; current != null; current = current.InnerException)
        {
            if (current is T match) return match;
        }

        return null;
    }
}
