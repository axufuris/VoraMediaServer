using Vora.Application.Integrations;

namespace Vora.Application.Tests.Integrations;

public class ApiKeyNetworksTests
{
    [Theory]
    [InlineData("192.168.1.20", "192.168.1.20")]
    [InlineData(" 10.0.0.0/8 ", "10.0.0.0/8")]
    [InlineData("192.168.1.77/24", "192.168.1.0/24")]
    [InlineData("::ffff:192.168.1.5", "192.168.1.5")]
    [InlineData("2001:db8::1/32", "2001:db8::/32")]
    [InlineData("0.0.0.0/0", "0.0.0.0/0")]
    public void An_address_or_network_is_written_one_way(string entry, string expected)
    {
        ApiKeyNetworks.TryNormalize(entry, out var normalized).Should().BeTrue();
        normalized.Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("example.com")]
    [InlineData("192.168.1.0/33")]
    [InlineData("192.168.1.0/-1")]
    [InlineData("192.168.1.0/abc")]
    [InlineData("300.1.1.1")]
    public void Anything_else_is_refused(string entry) =>
        ApiKeyNetworks.TryNormalize(entry, out _).Should().BeFalse();

    [Fact]
    public void No_list_lets_any_address_in()
    {
        ApiKeyNetworks.Allows([], "203.0.113.9").Should().BeTrue();
        ApiKeyNetworks.Allows([], null).Should().BeTrue();
    }

    [Theory]
    [InlineData("192.168.1.44", true)]
    [InlineData("::ffff:192.168.1.44", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("192.168.2.1", false)]
    [InlineData("203.0.113.9", false)]
    [InlineData(null, false)]
    [InlineData("not an address", false)]
    public void A_list_lets_in_only_its_addresses_and_networks(string? client, bool allowed) =>
        ApiKeyNetworks.Allows(["192.168.1.0/24", "10.1.2.3"], client).Should().Be(allowed);
}
