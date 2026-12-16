using System.Text;
using Vora.Application.Settings;

namespace Vora.Application.Net;

public static class LanDiscovery
{
    public const int Port = 7360;
    public const string Request = "vora-discover";
    public const int MaxRepliesPerSecond = 20;

    public static bool IsRequest(ReadOnlySpan<byte> payload) =>
        Encoding.ASCII.GetString(payload).Trim().Equals(Request, StringComparison.OrdinalIgnoreCase);
}

public sealed class LanDiscoveryReplyVM
{
    public required string Server { get; set; }
    public required Guid ServerId { get; set; }
    public required string Name { get; set; }
    public required string Version { get; set; }
    public required List<string> Addresses { get; set; }
    public int? HttpPort { get; set; }
}

public interface ILanDiscoveryManager
{
    Task<LanDiscoveryReplyVM?> BuildReplyAsync(int? httpPort);
}

public sealed class LanDiscoveryManager(ISystemSettingsRepository settingsRepo, ILocalAddressBook addressBook) : ILanDiscoveryManager
{
    public async Task<LanDiscoveryReplyVM?> BuildReplyAsync(int? httpPort)
    {
        var settings = await settingsRepo.GetSettingsAsync();
        if (!settings.LanDiscoveryEnabled)
        {
            return null;
        }

        var addresses = addressBook.Addresses.ToList();
        if (!string.IsNullOrWhiteSpace(settings.PublicBaseUrl))
        {
            addresses.Add(settings.PublicBaseUrl.Trim().TrimEnd('/'));
        }

        return new LanDiscoveryReplyVM
        {
            Server = "vora",
            ServerId = settings.ServerId,
            Name = settings.ServerName,
            Version = ServerVersion.Read(typeof(LanDiscoveryManager).Assembly).Version,
            Addresses = addresses.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            HttpPort = httpPort
        };
    }
}
