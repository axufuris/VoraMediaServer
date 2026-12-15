using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Vora.Application.Settings;

namespace Vora.Application.Tests.Settings;

public class ReachabilityProbeTests
{
    private const string Host = "mediaserver.tail5af919.ts.net";

    private sealed class Answers(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer());
    }

    private sealed class Fails(Exception failure) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(failure);
    }

    private static ReachabilityProbe Probe(HttpMessageHandler handler)
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(ReachabilityProbe.HttpClientName).Returns(_ => new HttpClient(handler, disposeHandler: false));
        return new ReachabilityProbe(factory);
    }

    private static HttpRequestException Socket(SocketError error) => new("failed", new SocketException((int)error));

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task Any_answer_counts_as_reachable(HttpStatusCode code)
    {
        var result = await Probe(new Answers(() => new HttpResponseMessage(code))).CheckAsync("https://203.0.113.9", TestContext.Current.CancellationToken);

        result.Should().Be(Reachability.Answered);
    }

    [Fact]
    public async Task A_failed_check_says_why()
    {
        var result = await Probe(new Fails(Socket(SocketError.ConnectionRefused))).CheckAsync("https://203.0.113.9", TestContext.Current.CancellationToken);

        result.Reachable.Should().BeFalse();
        result.Problem.Should().Be("203.0.113.9 refused the connection.");
    }

    [Theory]
    [InlineData("100.101.102.103")]
    [InlineData("100.64.0.1")]
    [InlineData("fd7a:115c:a1e0::1")]
    public void An_address_that_resolves_to_tailscale_inside_the_server_is_named_as_such(string resolvedTo)
    {
        var problem = ReachabilityProbe.Describe(new TaskCanceledException(), Host, [IPAddress.Parse(resolvedTo)]);

        problem.Should().Be($"{Host} resolves to {resolvedTo} inside the server. That is a Tailscale address, which Vora's Docker container can't reach.");
    }

    [Theory]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.1")]
    [InlineData("192.168.1.20")]
    [InlineData("fd00::1")]
    public void Addresses_outside_tailscale_ranges_are_not_tailscale(string address)
    {
        ReachabilityProbe.IsTailscale(IPAddress.Parse(address)).Should().BeFalse();
    }

    [Fact]
    public void A_name_that_does_not_resolve_is_named()
    {
        ReachabilityProbe.Describe(Socket(SocketError.HostNotFound), Host, [])
            .Should().Be($"{Host} doesn't resolve to an address inside Vora's container.");
    }

    [Fact]
    public void No_answer_in_time_is_a_timeout()
    {
        ReachabilityProbe.Describe(new TaskCanceledException(), Host, [IPAddress.Parse("203.0.113.9")])
            .Should().Be("No answer within 5 seconds.");
    }

    [Fact]
    public void No_route_names_the_address()
    {
        ReachabilityProbe.Describe(Socket(SocketError.NetworkUnreachable), Host, [IPAddress.Parse("203.0.113.9")])
            .Should().Be("Vora's container has no route to 203.0.113.9.");
    }

    [Fact]
    public void A_failed_https_handshake_is_named()
    {
        ReachabilityProbe.Describe(new HttpRequestException("ssl", new AuthenticationException("bad")), Host, [IPAddress.Parse("203.0.113.9")])
            .Should().Be("The secure (https) connection couldn't be set up.");
    }
}
