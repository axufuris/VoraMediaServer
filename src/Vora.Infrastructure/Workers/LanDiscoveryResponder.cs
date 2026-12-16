using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Devices;
using Vora.Application.Net;

namespace Vora.Infrastructure.Workers;

public sealed class LanDiscoveryResponder(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    TimeProvider clock,
    ILogger<LanDiscoveryResponder> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions ReplyJson = new(JsonSerializerDefaults.Web);

    private DateTimeOffset _windowStart;
    private int _repliesInWindow;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        UdpClient socket;
        try
        {
            socket = new UdpClient(new IPEndPoint(IPAddress.Any, LanDiscovery.Port)) { EnableBroadcast = true };
        }
        catch (SocketException ex)
        {
            logger.LogWarning("Apps on the local network can't find this server: UDP port {Port} is not available ({Reason})", LanDiscovery.Port, ex.SocketErrorCode);
            return;
        }

        using (socket)
        {
            var httpPort = HttpPort(configuration);
            while (!stoppingToken.IsCancellationRequested)
            {
                UdpReceiveResult received;
                try
                {
                    received = await socket.ReceiveAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (SocketException ex)
                {
                    logger.LogDebug("A local network discovery request could not be read ({Reason})", ex.SocketErrorCode);
                    continue;
                }

                if (!ShouldAnswer(received))
                {
                    continue;
                }

                try
                {
                    await AnswerAsync(socket, received.RemoteEndPoint, httpPort, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex) when (ex is SocketException or InvalidOperationException)
                {
                    logger.LogDebug(ex, "A local network discovery answer to {Address} failed", received.RemoteEndPoint.Address);
                }
            }
        }
    }

    private bool ShouldAnswer(UdpReceiveResult received)
    {
        if (!LanDiscovery.IsRequest(received.Buffer) || !ClientAddress.IsLocal(received.RemoteEndPoint.Address.ToString()))
        {
            return false;
        }

        var now = clock.GetUtcNow();
        if (now - _windowStart >= TimeSpan.FromSeconds(1))
        {
            _windowStart = now;
            _repliesInWindow = 0;
        }

        return ++_repliesInWindow <= LanDiscovery.MaxRepliesPerSecond;
    }

    private async Task AnswerAsync(UdpClient socket, IPEndPoint to, int? httpPort, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var reply = await scope.ServiceProvider.GetRequiredService<ILanDiscoveryManager>().BuildReplyAsync(httpPort);
        if (reply is null)
        {
            return;
        }

        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(reply, ReplyJson));
        await socket.SendAsync(payload, to, cancellationToken);
    }

    public static int? HttpPort(IConfiguration configuration)
    {
        var ports = configuration["ASPNETCORE_HTTP_PORTS"] ?? configuration["HTTP_PORTS"];
        var first = ports?.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return int.TryParse(first, out var port) && port is > 0 and < 65536 ? port : null;
    }
}
