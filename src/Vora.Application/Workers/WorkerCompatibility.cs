using System.Globalization;
using Vora.Transcoding.Workers;

namespace Vora.Application.Workers;

public static class WorkerCompatibility
{
    public static string? WhyRefused(string workerVersion, int workerProtocol, string serverVersion)
    {
        if (workerProtocol != WorkerProtocol.Version)
        {
            return $"The worker speaks protocol {workerProtocol} and the server protocol {WorkerProtocol.Version} "
                + $"(worker version {workerVersion}, server version {serverVersion}). Run the worker image of the server's version.";
        }
        if (!string.Equals(workerVersion, serverVersion, StringComparison.Ordinal))
        {
            return $"The worker is version {workerVersion} and the server is version {serverVersion}. Run the worker image of the server's version.";
        }
        return null;
    }

    public static string? WhyRefusedAtConnect(string? workerVersionHeader, string? workerProtocolHeader, string serverVersion)
    {
        if (string.IsNullOrWhiteSpace(workerVersionHeader)) return null;
        if (!int.TryParse(workerProtocolHeader, NumberStyles.None, CultureInfo.InvariantCulture, out var protocol)) return null;
        return WhyRefused(workerVersionHeader.Trim(), protocol, serverVersion);
    }
}
