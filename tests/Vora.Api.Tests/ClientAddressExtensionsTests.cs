using System.Net;
using Microsoft.AspNetCore.Http;
using Vora.Api.Extensions;
using Vora.Application.Settings;

namespace Vora.Api.Tests;

public class ClientAddressExtensionsTests
{
    private static HttpContext From(IPAddress? address)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = address;
        return context;
    }

    [Fact]
    public void An_ipv4_address_is_returned_as_written()
    {
        From(IPAddress.Parse("203.0.113.9")).GetClientAddress().Should().Be("203.0.113.9");
    }

    [Fact]
    public void An_ipv4_address_wrapped_in_ipv6_is_unwrapped()
    {
        From(IPAddress.Parse("::ffff:192.168.1.20")).GetClientAddress().Should().Be("192.168.1.20");
    }

    [Fact]
    public void An_ipv6_address_is_kept()
    {
        From(IPAddress.Parse("2001:db8::1")).GetClientAddress().Should().Be("2001:db8::1");
    }

    [Fact]
    public void A_request_without_an_address_has_none()
    {
        From(null).GetClientAddress().Should().BeNull();
    }

    private static HttpContext Forwarded(string proxy, string client)
    {
        var context = From(IPAddress.Parse(proxy));
        context.RememberDirectAddress();
        context.Connection.RemoteIpAddress = IPAddress.Parse(client);
        return context;
    }

    [Fact]
    public void An_api_key_checks_the_proxy_itself_when_no_proxy_is_named()
    {
        var context = Forwarded("192.168.1.2", "203.0.113.9");

        context.GetTrustedClientAddress(new ForwardedHeadersConfigOptions()).Should().Be("192.168.1.2");
        context.GetClientAddress().Should().Be("203.0.113.9");
    }

    [Fact]
    public void An_api_key_checks_the_forwarded_client_once_the_proxy_is_named()
    {
        var context = Forwarded("192.168.1.2", "203.0.113.9");

        context.GetTrustedClientAddress(new ForwardedHeadersConfigOptions { KnownProxies = ["192.168.1.2"] }).Should().Be("203.0.113.9");
        context.GetTrustedClientAddress(new ForwardedHeadersConfigOptions { KnownNetworks = ["192.168.1.0/24"] }).Should().Be("203.0.113.9");
        context.GetTrustedClientAddress(new ForwardedHeadersConfigOptions { Enabled = false, KnownProxies = ["192.168.1.2"] }).Should().Be("192.168.1.2");
        context.GetTrustedClientAddress(new ForwardedHeadersConfigOptions { KnownProxies = [" "] }).Should().Be("192.168.1.2");
    }

    [Fact]
    public void Without_the_middleware_the_connection_is_the_direct_address()
    {
        From(IPAddress.Parse("::ffff:10.0.0.4")).GetTrustedClientAddress(new ForwardedHeadersConfigOptions()).Should().Be("10.0.0.4");
    }
}
