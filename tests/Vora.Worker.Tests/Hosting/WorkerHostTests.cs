using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Worker.Connection;

namespace Vora.Worker.Tests.Hosting;

public sealed class WorkerHostTests
{
    [Fact]
    public void Each_http_request_stays_out_of_the_log_while_the_workers_own_lines_stay_in()
    {
        using var host = WorkerHost.Build([], LogLevel.Information);
        var loggers = host.Services.GetRequiredService<ILoggerFactory>();

        var requests = loggers.CreateLogger($"{WorkerHost.HttpClientLogCategory}.Default.LogicalHandler");
        requests.IsEnabled(LogLevel.Information).Should().BeFalse("a segment upload is several requests and would fill the log");
        requests.IsEnabled(LogLevel.Warning).Should().BeTrue();
        loggers.CreateLogger<ServerConnection>().IsEnabled(LogLevel.Information).Should().BeTrue();
    }
}
