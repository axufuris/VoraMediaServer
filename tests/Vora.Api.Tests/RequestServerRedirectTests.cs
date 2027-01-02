using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Api.Tests.Infra;
using Vora.Application.Webhooks;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Api.Tests;

public sealed class RequestServerRedirectTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>, IAsyncLifetime
{
    private const string Key = "made-up-key";
    private readonly ConcurrentQueue<(string Method, string Path, string? Key)> _seen = [];
    private WebApplication _standIn = null!;
    private Func<HttpContext, Task> _answer = _ => Task.CompletedTask;

    private int Port => new Uri(_standIn.Urls.Single()).Port;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _standIn = builder.Build();
        _standIn.Run(context =>
        {
            _seen.Enqueue((context.Request.Method, context.Request.Path, context.Request.Headers["X-Api-Key"].FirstOrDefault()));
            return _answer(context);
        });
        await _standIn.StartAsync(Token);
    }

    public async ValueTask DisposeAsync() => await _standIn.DisposeAsync();

    private IRequestProvider Provider(string id) => factory.Services.GetServices<IVoraPlugin>().OfType<IRequestProvider>().Single(provider => provider.Id == id);

    private Task<IEnumerable<ProviderOptionDto>> Folders(string id, string urlBase = "") => Provider(id).GetRootFoldersAsync("127.0.0.1", Port, false, urlBase, Key, Token);

    private void SendTo(string location, int status = 302) => _answer = context =>
    {
        context.Response.StatusCode = status;
        context.Response.Headers.Location = location;
        return Task.CompletedTask;
    };

    private void SitUnder(string urlBase, string json) => _answer = async context =>
    {
        if (context.Request.Path.StartsWithSegments(urlBase)) await context.Response.WriteAsync(json);
        else
        {
            context.Response.StatusCode = 307;
            context.Response.Headers.Location = $"{urlBase}{context.Request.Path}{context.Request.QueryString}";
        }
    };

    [Theory]
    [InlineData("chaptarr_requester", "Chaptarr")]
    [InlineData("kapowarr_requester", "Kapowarr")]
    [InlineData("lazylibrarian_requester", "LazyLibrarian")]
    [InlineData("mylar_requester", "Mylar3")]
    [InlineData("radarr_requester", "Radarr")]
    [InlineData("sonarr_requester", "Sonarr")]
    public async Task An_authentik_sign_in_page_is_named_and_not_followed(string id, string name)
    {
        SendTo("/outpost.goauthentik.io/start?rd=http://127.0.0.1/api?api_key=made-up-key");

        var failure = (await FluentActions.Awaiting(() => Folders(id)).Should().ThrowAsync<InvalidOperationException>()).Which.Message;

        failure.Should().StartWith($"An authentik sign-in page is in front of {name}: Vora asked 127.0.0.1:{Port}/").And.Contain($"was sent to 127.0.0.1:{Port}/outpost.goauthentik.io/start.").And.Contain("home network address");
        failure.Should().NotContain(Key).And.NotContain("?");
        _seen.Should().ContainSingle();
    }

    [Theory]
    [InlineData("chaptarr_requester")]
    [InlineData("radarr_requester")]
    [InlineData("sonarr_requester")]
    public async Task The_key_never_goes_to_another_host(string id)
    {
        SendTo($"http://localhost:{Port}/elsewhere");

        await FluentActions.Awaiting(() => Folders(id)).Should().ThrowAsync<InvalidOperationException>().WithMessage($"127.0.0.1:{Port}/* sent Vora on to localhost:{Port}/elsewhere. Check*");

        _seen.Should().ContainSingle();
    }

    [Fact]
    public async Task Folders_for_webhooks_keep_the_key_on_its_host_too()
    {
        SendTo($"http://localhost:{Port}/elsewhere");
        using var scope = factory.Services.CreateScope();

        await FluentActions.Awaiting(() => scope.ServiceProvider.GetRequiredService<IArrRootFolderClient>().GetRootFoldersAsync($"http://127.0.0.1:{Port}", "api/v3/rootfolder", Key, Token)).Should().ThrowAsync<HttpRequestException>();

        _seen.Should().ContainSingle();
    }

    [Fact]
    public async Task Chaptarr_under_a_missing_url_base_says_which_one_to_set()
    {
        SitUnder("/chaptarr", "[]");

        await FluentActions.Awaiting(() => Folders("chaptarr_requester")).Should().ThrowAsync<InvalidOperationException>().WithMessage("*Set the URL base to /chaptarr.");
    }

    [Fact]
    public async Task Radarr_under_a_missing_url_base_keeps_working_and_takes_a_request()
    {
        SitUnder("/radarr", """[{"path":"/movies"}]""");

        (await Folders("radarr_requester")).Should().ContainSingle(folder => folder.Id == "/movies");
        (await Provider("radarr_requester").SubmitRequestAsync("42", "A Film", "127.0.0.1", Port, false, "", Key, "{}", Token)).Should().BeTrue();

        _seen.Last().Should().Be(("POST", "/radarr/api/v3/movie", Key));
    }

    [Fact]
    public async Task A_request_turned_into_a_read_by_a_redirect_is_not_taken_as_sent()
    {
        SendTo("/radarr/api/v3/movie", 301);

        (await Provider("radarr_requester").SubmitRequestAsync("42", "A Film", "127.0.0.1", Port, false, "", Key, "{}", Token)).Should().BeFalse();

        _seen.Should().ContainSingle();
    }

    [Fact]
    public async Task A_loop_of_redirects_ends()
    {
        SendTo("/again");

        await FluentActions.Awaiting(() => Folders("radarr_requester")).Should().ThrowAsync<InvalidOperationException>();

        _seen.Should().HaveCount(6);
    }

    [Theory]
    [InlineData("<html>Sign in</html>", 200, "The answer didn't come from Radarr. Check the address and URL base.")]
    [InlineData("", 401, "Radarr refused the API key.")]
    [InlineData("", 500, "Radarr answered with error 500.")]
    public async Task Radarr_says_what_is_wrong_with_an_answer(string body, int status, string message)
    {
        _answer = context =>
        {
            context.Response.StatusCode = status;
            return context.Response.WriteAsync(body);
        };

        await FluentActions.Awaiting(() => Folders("radarr_requester")).Should().ThrowAsync<InvalidOperationException>().WithMessage(message);
    }
}
