using Microsoft.Extensions.Configuration;

namespace Vora.Application.Settings;

public static class ListeningPort
{
    public static int? Http(IConfiguration configuration)
    {
        var ports = configuration["ASPNETCORE_HTTP_PORTS"] ?? configuration["HTTP_PORTS"];
        var first = ports?.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return int.TryParse(first, out var port) && port is > 0 and < 65536 ? port : null;
    }
}
