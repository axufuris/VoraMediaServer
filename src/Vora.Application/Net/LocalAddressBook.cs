using System.Net;
using Vora.Application.Devices;

namespace Vora.Application.Net;

public interface ILocalAddressBook
{
    void Record(string scheme, string host, string? remoteIp);
    IReadOnlyList<string> Addresses { get; }
}

public sealed class LocalAddressBook : ILocalAddressBook
{
    private const int MaxAddresses = 3;
    private static readonly string[] HomeNetworkSuffixes = [".local", ".lan", ".home", ".internal", ".home.arpa"];

    private readonly object _gate = new();
    private readonly List<string> _addresses = new();

    public IReadOnlyList<string> Addresses
    {
        get
        {
            lock (_gate)
            {
                return _addresses.ToList();
            }
        }
    }

    public void Record(string scheme, string host, string? remoteIp)
    {
        if (!IsHomeAddress(scheme, host, remoteIp))
        {
            return;
        }

        var address = $"{scheme.ToLowerInvariant()}://{host.ToLowerInvariant()}";
        lock (_gate)
        {
            if (_addresses.Count > 0 && _addresses[0] == address)
            {
                return;
            }

            _addresses.Remove(address);
            _addresses.Insert(0, address);
            if (_addresses.Count > MaxAddresses)
            {
                _addresses.RemoveAt(_addresses.Count - 1);
            }
        }
    }

    public static bool IsHomeAddress(string scheme, string host, string? remoteIp)
    {
        if (scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(host) || !ClientAddress.IsLocal(remoteIp) || IsLoopback(remoteIp))
        {
            return false;
        }

        var name = HostName(host);
        if (IPAddress.TryParse(name, out var address))
        {
            return !IPAddress.IsLoopback(address) && ClientAddress.IsLocal(address.ToString());
        }

        if (name.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !name.Contains('.') || HomeNetworkSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsLoopback(string? ip) =>
        IPAddress.TryParse(ip, out var address) && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    private static string HostName(string host)
    {
        if (host.StartsWith('['))
        {
            var end = host.IndexOf(']');
            return end > 0 ? host[1..end] : host;
        }

        var colon = host.LastIndexOf(':');
        return colon > 0 && host.IndexOf(':') == colon ? host[..colon] : host;
    }
}
