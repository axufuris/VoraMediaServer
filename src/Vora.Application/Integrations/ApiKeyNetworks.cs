using System.Net;
using System.Net.Sockets;

namespace Vora.Application.Integrations;

public static class ApiKeyNetworks
{
    public static bool TryNormalize(string entry, out string normalized)
    {
        normalized = string.Empty;
        var trimmed = entry.Trim();
        if (trimmed.Length == 0) return false;

        var slash = trimmed.IndexOf('/');
        if (slash < 0)
        {
            if (!IPAddress.TryParse(trimmed, out var single)) return false;
            normalized = Unmapped(single).ToString();
            return true;
        }

        if (!IPAddress.TryParse(trimmed[..slash], out var parsed)
            || !int.TryParse(trimmed[(slash + 1)..], out var prefix))
        {
            return false;
        }

        var address = Unmapped(parsed);
        var bits = address.GetAddressBytes().Length * 8;
        if (prefix < 0 || prefix > bits) return false;

        normalized = new IPNetwork(Masked(address, prefix), prefix).ToString();
        return true;
    }

    public static bool Allows(IReadOnlyList<string> allowed, string? clientAddress)
    {
        if (allowed.Count == 0) return true;
        if (string.IsNullOrWhiteSpace(clientAddress) || !IPAddress.TryParse(clientAddress, out var parsed)) return false;

        var address = Unmapped(parsed);
        foreach (var entry in allowed)
        {
            if (entry.Contains('/'))
            {
                if (IPNetwork.TryParse(entry, out var network) && network.Contains(address)) return true;
            }
            else if (IPAddress.TryParse(entry, out var single) && Unmapped(single).Equals(address))
            {
                return true;
            }
        }
        return false;
    }

    private static IPAddress Masked(IPAddress address, int prefix)
    {
        var bytes = address.GetAddressBytes();
        for (var i = 0; i < bytes.Length; i++)
        {
            var keep = Math.Clamp(prefix - i * 8, 0, 8);
            bytes[i] &= (byte)(0xFF << (8 - keep));
        }
        return new IPAddress(bytes);
    }

    private static IPAddress Unmapped(IPAddress address) =>
        address.AddressFamily == AddressFamily.InterNetworkV6 && address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
