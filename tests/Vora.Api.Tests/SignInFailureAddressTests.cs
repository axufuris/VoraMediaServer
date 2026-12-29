using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vora.Api.Tests.Infra;
using Vora.Application.Integrations;

namespace Vora.Api.Tests;

public class SignInFailureAddressTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private const string Proxy = "192.168.1.2";
    private const string Claimed = "203.0.113.50";

    private sealed class PeerAddress : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, rest) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(Proxy);
                return rest(context);
            });
            next(app);
        };
    }

    private readonly ISignInFailureWebhooks _failures = Substitute.For<ISignInFailureWebhooks>();

    private WebApplicationFactory<Program> Host(string? knownProxy) => factory.WithWebHostBuilder(builder =>
    {
        if (knownProxy != null) builder.UseSetting("ForwardedHeaders:KnownProxies:0", knownProxy);
        builder.ConfigureTestServices(services =>
        {
            services.AddTransient<IStartupFilter, PeerAddress>();
            services.RemoveAll<ISignInFailureWebhooks>();
            services.AddSingleton(_failures);
        });
    });

    private static async Task<HttpStatusCode> FailSignInAsync(WebApplicationFactory<Program> host, string login)
    {
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = login, password = "not-the-password" })
        };
        request.Headers.Add("X-Forwarded-For", Claimed);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    [Fact]
    public async Task A_failed_sign_in_is_reported_from_the_connection_when_no_proxy_is_named()
    {
        var login = $"nobody-{Guid.NewGuid():N}@example.test";

        (await FailSignInAsync(Host(null), login)).Should().Be(HttpStatusCode.Unauthorized);

        _failures.Received(1).Report(login, Proxy);
        _failures.DidNotReceive().Report(Arg.Any<string?>(), Claimed);
    }

    [Fact]
    public async Task A_failed_sign_in_is_reported_from_the_forwarded_address_once_the_proxy_is_named()
    {
        var login = $"nobody-{Guid.NewGuid():N}@example.test";

        (await FailSignInAsync(Host(Proxy), login)).Should().Be(HttpStatusCode.Unauthorized);

        _failures.Received(1).Report(login, Claimed);
    }
}
