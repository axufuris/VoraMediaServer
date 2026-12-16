using Microsoft.Extensions.Hosting.WindowsServices;

namespace Vora.Api.Extensions;

public static class VoraHostOptions
{
    public const string WindowsServiceName = "Vora";

    public static WebApplicationOptions For(string[] args) => new()
    {
        Args = args,
        ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null
    };
}
