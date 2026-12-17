using Microsoft.Extensions.Configuration;
using Vora.Application.Settings;

namespace Vora.Application.Tests.Settings;

public class RemoteAccessLocalPortTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    [Fact]
    public void The_router_forwards_to_the_port_a_Windows_install_listens_on()
    {
        RemoteAccessManager.LocalPortFor(Config(("ASPNETCORE_HTTP_PORTS", "8096"))).Should().Be(8096);
    }

    [Fact]
    public void The_prefixless_key_the_environment_provider_also_loads_is_read()
    {
        RemoteAccessManager.LocalPortFor(Config(("HTTP_PORTS", "18096"))).Should().Be(18096);
    }

    [Fact]
    public void The_first_of_several_ports_is_taken()
    {
        RemoteAccessManager.LocalPortFor(Config(("ASPNETCORE_HTTP_PORTS", "8920; 8096"))).Should().Be(8920);
    }

    [Fact]
    public void InternalPort_still_wins_for_a_Docker_bridge_whose_host_port_differs()
    {
        RemoteAccessManager.LocalPortFor(Config(("ASPNETCORE_HTTP_PORTS", "8080"), ("InternalPort", "8888"))).Should().Be(8888);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("70000")]
    public void An_InternalPort_out_of_range_is_ignored(string internalPort)
    {
        RemoteAccessManager.LocalPortFor(Config(("ASPNETCORE_HTTP_PORTS", "8096"), ("InternalPort", internalPort))).Should().Be(8096);
    }

    [Fact]
    public void With_nothing_set_it_stays_8080()
    {
        RemoteAccessManager.LocalPortFor(Config()).Should().Be(8080);
        RemoteAccessManager.LocalPortFor(Config(("ASPNETCORE_HTTP_PORTS", "not-a-port"))).Should().Be(8080);
    }

    [Fact]
    public void LAN_discovery_and_remote_access_read_the_same_port()
    {
        var config = Config(("ASPNETCORE_HTTP_PORTS", "8096"));

        ListeningPort.Http(config).Should().Be(RemoteAccessManager.LocalPortFor(config));
        ListeningPort.Http(Config()).Should().BeNull();
    }
}
