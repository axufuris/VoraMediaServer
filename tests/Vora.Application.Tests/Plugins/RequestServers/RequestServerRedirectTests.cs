using System.Net;
using Vora.Plugins.Providers.RequestServers;

namespace Vora.Application.Tests.Plugins.RequestServers;

public sealed class RequestServerRedirectTests
{
    private const string Asked = "https://books.test/api/v1/rootfolder";

    private static string Explain(string asked, string location) =>
        RequestServerRedirect.Of(Answer(new HttpRequestMessage(HttpMethod.Get, asked), location))!.Explain("Chaptarr");

    private static HttpResponseMessage Answer(HttpRequestMessage request, string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Redirect) { RequestMessage = request };
        response.Headers.TryAddWithoutValidation("Location", location);
        return response;
    }

    [Theory]
    [InlineData("https://sso.test/application/o/authorize/?client_id=abc", "An authentik sign-in page is in front of Chaptarr: Vora asked books.test/api/v1/rootfolder and was sent to sso.test/application/o/authorize/.*")]
    [InlineData("https://team.cloudflareaccess.com/cdn-cgi/access/x?kid=abc", "A sign-in page is in front of Chaptarr:*")]
    [InlineData("https://auth.books.test/?rd=abc", "A sign-in page is in front of Chaptarr:*sent to auth.books.test/.*")]
    [InlineData("/login?returnUrl=/api", "A sign-in page is in front of Chaptarr:*")]
    [InlineData("https://user:secret@other.test/blogin", "books.test/api/v1/rootfolder sent Vora on to other.test/blogin. Check the host*home network address and port.")]
    [InlineData("/shelf/api/v1/rootfolder", "*Set the URL base to /shelf.")]
    public void A_redirect_says_where_it_went_and_what_to_do(string location, string message) =>
        Explain(Asked, location).Should().Match(message).And.NotContainAny("abc", "secret");

    [Fact]
    public void A_wrong_url_base_and_plain_http_are_named()
    {
        Explain("https://books.test/wrong/api/v1/rootfolder", "/api/v1/rootfolder").Should().EndWith("Leave the URL base empty.");
        Explain("http://books.test/api/v1/rootfolder", "https://books.test/api/v1/rootfolder").Should().EndWith("Choose HTTPS and port 443.");
    }

    [Theory]
    [InlineData("ftp://books.test/x")]
    [InlineData("")]
    public void A_target_that_is_no_web_address_is_no_redirect_to_explain(string location) =>
        RequestServerRedirect.Of(Answer(new HttpRequestMessage(HttpMethod.Get, Asked), location)).Should().BeNull();

    [Theory]
    [InlineData("https://elsewhere.test/a?token=abc", "The request server at books.test/api sent Vora on to elsewhere.test/a, and Vora didn't follow")]
    [InlineData("/outpost.goauthentik.io/start?rd=abc", "The request server at books.test/api sent Vora on to books.test/outpost.goauthentik.io/start (a sign-in page), and Vora didn't follow")]
    public async Task A_redirect_is_logged_without_its_query_or_the_key(string location, string line)
    {
        var host = new RequestServerTestHost();
        using var client = new HttpClient(new RequestServerRedirectHandler(host.Logger<RequestServerRedirectHandler>(), followsItsOwnHost: true) { InnerHandler = new Sends(location) });
        client.DefaultRequestHeaders.Add("X-Api-Key", "made-up-key");

        await client.GetAsync("https://books.test/api?apikey=made-up-key", TestContext.Current.CancellationToken);

        host.Warnings.Single().Trim().Should().Be(line);
    }

    [Fact]
    public async Task Https_is_never_left_for_plain_http()
    {
        var host = new RequestServerTestHost();
        var sends = new Sends("http://books.test/api");
        using var client = new HttpClient(new RequestServerRedirectHandler(host.Logger<RequestServerRedirectHandler>(), followsItsOwnHost: true) { InnerHandler = sends });

        await client.GetAsync("https://books.test/api", TestContext.Current.CancellationToken);

        sends.Calls.Should().Be(1);
    }

    private sealed class Sends(string location) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Answer(request, location));
        }
    }
}
