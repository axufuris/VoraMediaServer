using System.Net;
using System.Net.Sockets;

namespace Vora.ServerSetup.Tests;

public class PortsTests
{
    [Fact]
    public void A_port_anything_listens_on_is_taken_whichever_address_it_is_on()
    {
        IPEndPoint[] listening = [new(IPAddress.IPv6Any, 8080), new(IPAddress.Loopback, 54329)];

        Ports.IsFree(8080, listening).Should().BeFalse();
        Ports.IsFree(54329, listening).Should().BeFalse();
        Ports.IsFree(8096, listening).Should().BeTrue();
    }

    [Fact]
    public void A_real_listener_makes_its_port_taken()
    {
        using var socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp) { DualMode = true };
        socket.Bind(new IPEndPoint(IPAddress.IPv6Any, 0));
        socket.Listen();
        var port = socket.LocalEndPoint is IPEndPoint bound ? bound.Port : 0;
        port.Should().BePositive();

        Ports.IsFree(port).Should().BeFalse();
    }
}
