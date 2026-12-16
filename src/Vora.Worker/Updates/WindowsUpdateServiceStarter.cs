using System.Runtime.Versioning;
using System.ServiceProcess;

namespace Vora.Worker.Updates;

[SupportedOSPlatform("windows")]
internal sealed class WindowsUpdateServiceStarter : IUpdateServiceStarter
{
    public void Start(string serviceName)
    {
        using var service = new ServiceController(serviceName);
        service.Start();
    }
}
