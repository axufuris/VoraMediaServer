using System.Net;
using Vora.Application.Settings;

namespace Vora.Api.Extensions;

public sealed record DirectConnectionAddress(IPAddress? Address);

public static class ClientAddressExtensions
{
    private const string MappedIpv4Prefix = "::ffff:";

    public static string? GetClientAddress(this HttpContext context) => Normalize(context.Connection.RemoteIpAddress);

    public static string? GetDirectClientAddress(this HttpContext context) =>
        Normalize(context.Features.Get<DirectConnectionAddress>() is { } direct ? direct.Address : context.Connection.RemoteIpAddress);

    public static string? GetTrustedClientAddress(this HttpContext context, ForwardedHeadersConfigOptions forwarding) =>
        TrustsConfiguredProxies(forwarding) ? context.GetClientAddress() : context.GetDirectClientAddress();

    public static bool TrustsConfiguredProxies(ForwardedHeadersConfigOptions forwarding) =>
        forwarding.Enabled && (forwarding.KnownProxies.Any(p => !string.IsNullOrWhiteSpace(p)) || forwarding.KnownNetworks.Any(n => !string.IsNullOrWhiteSpace(n)));

    public static void RememberDirectAddress(this HttpContext context) =>
        context.Features.Set(new DirectConnectionAddress(context.Connection.RemoteIpAddress));

    private static string? Normalize(IPAddress? ip)
    {
        var address = ip?.ToString();
        if (string.IsNullOrWhiteSpace(address)) return null;

        return address.StartsWith(MappedIpv4Prefix, StringComparison.Ordinal) ? address[MappedIpv4Prefix.Length..] : address;
    }
}
