using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Open.Nat;
using Vora.Application.Settings.ViewModels;

namespace Vora.Application.Settings;

public interface IRemoteAccessManager
{
    Task<RemoteAccessStatusVM> GetStatusAsync();
    Task<RemoteAccessStatusVM> ApplySettingsAsync(UpdateRemoteAccessRequest request);
    Task BootUpnpMappingAsync();
}

public class RemoteAccessManager(
    ISystemSettingsRepository settingsRepo,
    IConfiguration config,
    IHttpClientFactory httpClientFactory,
    ReachabilityProbe reachabilityProbe,
    ILogger<RemoteAccessManager> logger) : IRemoteAccessManager
{
    private const int DefaultPublicPort = 32080;
    private const int DefaultLocalPort = 8080;
    private const string MappingName = "Vora Media Server";
    private const int UpnpDiscoveryTimeoutMs = 5000;
    private const int UpnpCleanupTimeoutMs = 3000;
    private const int PublicIpFallbackTimeoutSeconds = 3;

    public async Task<RemoteAccessStatusVM> GetStatusAsync()
    {
        var settings = await settingsRepo.GetRemoteAccessSettingsAsync();
        return await CheckAndMapPortAsync(
            settings.EnableRemoteAccess,
            settings.ManuallySpecifyPublicPort,
            settings.PublicPort > 0 ? settings.PublicPort : DefaultPublicPort,
            settings.ExternalUrl,
            forceUpdate: false, failedProbe: LogLevel.Debug);
    }

    public async Task<RemoteAccessStatusVM> ApplySettingsAsync(UpdateRemoteAccessRequest request)
    {
        try
        {
            var settings = await settingsRepo.GetSettingsForUpdateAsync();
            settings.EnableRemoteAccess = request.IsEnabled;
            settings.ManuallySpecifyPublicPort = request.ManuallySpecifyPort;
            settings.PublicPort = request.PublicPort > 0 ? request.PublicPort : DefaultPublicPort;
            settings.RemoteAccessExternalUrl = string.IsNullOrWhiteSpace(request.ExternalUrl) ? null : request.ExternalUrl.Trim();
            await settingsRepo.SaveChangesAsync();

            return await CheckAndMapPortAsync(settings.EnableRemoteAccess, settings.ManuallySpecifyPublicPort, settings.PublicPort, settings.RemoteAccessExternalUrl, forceUpdate: true, failedProbe: LogLevel.Warning);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to apply remote-access settings.");
            throw;
        }
    }

    public async Task BootUpnpMappingAsync()
    {
        var settings = await settingsRepo.GetRemoteAccessSettingsAsync();
        if (!settings.EnableRemoteAccess)
        {
            return;
        }

        await CheckAndMapPortAsync(
            isEnabled: true,
            settings.ManuallySpecifyPublicPort,
            settings.PublicPort > 0 ? settings.PublicPort : DefaultPublicPort,
            settings.ExternalUrl,
            forceUpdate: true,
            failedProbe: LogLevel.Information);
    }

    private async Task<RemoteAccessStatusVM> CheckAndMapPortAsync(bool isEnabled, bool manualPort, int publicPort, string? externalUrl, bool forceUpdate, LogLevel failedProbe)
    {
        var normalizedUrl = NormalizeExternalUrl(externalUrl);
        var status = new RemoteAccessStatusVM
        {
            IsEnabled = isEnabled,
            ManuallySpecifyPort = manualPort,
            PublicPort = publicPort,
            LocalIp = GetLocalIpAddress(),
            LocalPort = LocalPortFor(config),
            ExternalUrl = normalizedUrl
        };

        if (!isEnabled)
        {
            await RemoveExistingMappingsAsync(status.LocalPort);
            return status;
        }

        if (!string.IsNullOrWhiteSpace(normalizedUrl))
        {
            status.PublicIp = await GetPublicIpFallbackAsync();
            status.AccessUrl = normalizedUrl;
            await ProbeAsync(status, failedProbe);
            return status;
        }

        try
        {
            var device = await DiscoverNatDeviceAsync(UpnpDiscoveryTimeoutMs);
            status.UpnpSupported = true;
            status.PublicIp = (await device.GetExternalIPAsync()).ToString();

            if (forceUpdate)
            {
                await RemoveExistingMappingsAsync(status.LocalPort, device);
                await device.CreatePortMapAsync(new Mapping(Protocol.Tcp, status.LocalPort, status.PublicPort, MappingName));
            }
        }
        catch (NatDeviceNotFoundException)
        {
            status.UpnpSupported = false;
            status.ErrorMessage = "Your router does not support UPnP, or it is disabled. Configure port forwarding on your router, or set an external URL below if you reach Vora through a reverse proxy.";
            status.PublicIp = await GetPublicIpFallbackAsync();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "UPnP port mapping failed.");
            status.UpnpSupported = false;
            status.ErrorMessage = $"Failed to configure router: {ex.Message}";
            status.PublicIp = await GetPublicIpFallbackAsync();
        }

        if (!string.IsNullOrWhiteSpace(status.PublicIp))
        {
            status.AccessUrl = $"http://{status.PublicIp}:{status.PublicPort}";
            await ProbeAsync(status, failedProbe);
        }

        return status;
    }

    private async Task ProbeAsync(RemoteAccessStatusVM status, LogLevel failedProbe)
    {
        var result = await reachabilityProbe.CheckAsync(status.AccessUrl);
        status.Reachable = result.Reachable;
        status.ReachabilityProblem = result.Problem;
        if (result.Reachable) return;

        logger.Log(failedProbe, "Vora couldn't reach its public address {Url} from inside the server: {Problem} People outside may still reach it; this only tests the server's own view.", status.AccessUrl, result.Problem);
    }

    private static string? NormalizeExternalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed;
        }
        return trimmed.TrimEnd('/');
    }

    private async Task RemoveExistingMappingsAsync(int localPort, NatDevice? specificDevice = null)
    {
        try
        {
            var device = specificDevice ?? await DiscoverNatDeviceAsync(UpnpCleanupTimeoutMs);
            var mappings = await device.GetAllMappingsAsync();
            foreach (var mapping in mappings)
            {
                if (mapping.Description == MappingName || mapping.PrivatePort == localPort)
                {
                    await device.DeletePortMapAsync(mapping);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not clean up existing UPnP mappings (likely no router/UPnP available).");
        }
    }

    private static async Task<NatDevice> DiscoverNatDeviceAsync(int timeoutMs)
    {
        var discoverer = new NatDiscoverer();
        using var cts = new CancellationTokenSource(timeoutMs);
        return await discoverer.DiscoverDeviceAsync(PortMapper.Upnp | PortMapper.Pmp, cts);
    }

    public static int LocalPortFor(IConfiguration config)
    {
        var configured = config.GetValue<int?>("InternalPort");
        if (configured is > 0 and < 65536) return configured.Value;
        return ListeningPort.Http(config) ?? DefaultLocalPort;
    }

    private static string GetLocalIpAddress()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            return (socket.LocalEndPoint as IPEndPoint)?.Address.ToString() ?? "127.0.0.1";
        }
        catch
        {
            return "127.0.0.1";
        }
    }

    private async Task<string> GetPublicIpFallbackAsync()
    {
        try
        {
            var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(PublicIpFallbackTimeoutSeconds);
            return (await client.GetStringAsync("https://api.ipify.org")).Trim();
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Public IP fallback lookup failed.");
            return "Unknown";
        }
    }
}
