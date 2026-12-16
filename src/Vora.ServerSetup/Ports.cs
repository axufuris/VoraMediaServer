using System.Net;
using System.Net.NetworkInformation;
using Vora.Transcoding.Hosting.Setup;

namespace Vora.ServerSetup;

internal static class Ports
{
    public const int FirstDatabasePort = 54329;
    private const int DatabasePortsToTry = 100;

    public static bool IsFree(int port) => IsFree(port, Listening());

    public static bool IsFree(int port, IEnumerable<IPEndPoint> listening) => listening.All(endpoint => endpoint.Port != port);

    public static int FreeDatabasePort()
    {
        var listening = Listening();
        for (var port = FirstDatabasePort; port < FirstDatabasePort + DatabasePortsToTry; port++)
        {
            if (IsFree(port, listening)) return port;
        }
        throw new ServiceSetupException($"No free port for the database between {FirstDatabasePort} and {FirstDatabasePort + DatabasePortsToTry - 1}.");
    }

    public static bool IsValid(int port) => port is > 0 and <= 65535;

    private static IPEndPoint[] Listening() => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
}
