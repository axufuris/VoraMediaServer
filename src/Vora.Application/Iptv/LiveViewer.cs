using System.Security.Cryptography;
using System.Text;

namespace Vora.Application.Iptv;

public static class LiveViewer
{
    public static Guid Key(Guid profileId, string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return profileId;

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{profileId:N}/{deviceId.Trim()}"));
        return new Guid(hash.AsSpan(0, 16));
    }
}
