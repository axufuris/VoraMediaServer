using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Api.Extensions;
using Vora.Api.Hubs;
using Vora.Api.Tests.Infra;
using Vora.Application.Workers;
using Vora.Infrastructure.Workers;
using Vora.Transcoding.Workers;
using static Vora.Api.Tests.Workers.WorkerTestKit;

namespace Vora.Api.Tests.Workers;

public sealed class TranscodeWorkersOffTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private static readonly Type[] WorkerServices =
    [
        typeof(IWorkerRegistry),
        typeof(WorkerJoinAttempts),
        typeof(TranscodeWorkerWatchdog),
        typeof(WorkerJoinTokenHandler),
        typeof(IWorkerJobs),
        typeof(IWorkerChannel),
        typeof(TranscodeWorkerDispatch)
    ];

    private static readonly Type[] DispatchServices = [typeof(IWorkerChannel), typeof(TranscodeWorkerDispatch)];

    [Fact]
    public async Task Off_by_default_the_worker_hub_and_list_answer_like_any_unknown_route()
    {
        using var admin = Admin(factory);
        using var worker = Bearer(factory, JoinToken);

        var unknownApi = await admin.GetAsync("/api/admin/no-such-route", TestContext.Current.CancellationToken);
        var list = await admin.GetAsync("/api/admin/workers", TestContext.Current.CancellationToken);
        var negotiate = await NegotiateAsync(worker, WorkerProtocol.HubPath);
        var negotiateAsAdmin = await NegotiateAsync(admin, WorkerProtocol.HubPath);

        unknownApi.StatusCode.Should().Be(HttpStatusCode.NotFound);
        list.StatusCode.Should().Be(HttpStatusCode.NotFound);
        negotiate.StatusCode.Should().Be(HttpStatusCode.NotFound);
        negotiateAsAdmin.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ProblemAsync(list)).Should().Be(await ProblemAsync(unknownApi));
        (await ProblemAsync(negotiate)).Should().Be(await ProblemAsync(unknownApi));
    }

    private static async Task<string> ProblemAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var root = problem.RootElement;
        return $"{response.Content.Headers.ContentType?.MediaType} {root.GetProperty("status")} {root.GetProperty("title")} {root.GetProperty("type")}";
    }

    [Fact]
    public async Task Off_by_default_nothing_for_workers_is_registered_or_mapped()
    {
        using var client = factory.CreateClient();

        factory.Services.GetService<IWorkerRegistry>().Should().BeNull();
        factory.Services.GetService<WorkerJoinAttempts>().Should().BeNull();
        (await factory.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetSchemeAsync(WorkerJoinTokenHandler.SchemeName)).Should().BeNull();
        factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText ?? string.Empty)
            .Should().NotContain(route => route.StartsWith(WorkerProtocol.HubPath, StringComparison.OrdinalIgnoreCase)
                || route.StartsWith("/api/admin/workers", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("--Workers:Enabled=true|--Workers:JoinToken=a-token")]
    [InlineData("--Workers:Enabled=true|--Workers:JoinToken=a-token|--Workers:Dispatch=false")]
    public void Without_dispatch_nothing_sends_transcodes_to_workers(string args)
    {
        var services = VoraServices(args.Split('|', StringSplitOptions.RemoveEmptyEntries));

        services.Should().Contain(descriptor => descriptor.ServiceType == typeof(IWorkerJobs));
        services.Should().NotContain(descriptor => DispatchServices.Contains(descriptor.ServiceType));
    }

    [Fact]
    public void With_dispatch_the_transcoder_gets_the_dispatch()
    {
        var services = VoraServices(["--Workers:Enabled=true", "--Workers:JoinToken=a-token", "--Workers:Dispatch=true"]);

        services.Should().Contain(descriptor => descriptor.ServiceType == typeof(IWorkerChannel) && descriptor.ImplementationType == typeof(SignalRWorkerChannel));
        services.Should().Contain(descriptor => descriptor.ServiceType == typeof(TranscodeWorkerDispatch));
    }

    [Fact]
    public async Task Without_dispatch_the_job_routes_answer_like_any_unknown_route()
    {
        await using var host = factory.WithWorkers(JoinToken);
        using var client = host.CreateClient();

        var source = await client.GetAsync($"/api/workers/jobs/{Guid.NewGuid():N}/source", TestContext.Current.CancellationToken);
        var segment = await client.PutAsync($"/api/workers/jobs/{Guid.NewGuid():N}/segments/{Guid.NewGuid()}_0.ts", new ByteArrayContent([1]), TestContext.Current.CancellationToken);

        source.StatusCode.Should().Be(HttpStatusCode.NotFound);
        segment.StatusCode.Should().Be(HttpStatusCode.NotFound);
        host.Services.GetService<TranscodeWorkerDispatch>().Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("--Workers:Enabled=false|--Workers:JoinToken=a-token")]
    [InlineData("--Workers:Enabled=true")]
    [InlineData("--Workers:Enabled=true|--Workers:JoinToken=   ")]
    [InlineData("--Workers:Dispatch=true")]
    [InlineData("--Workers:Enabled=true|--Workers:Dispatch=true")]
    public void Unless_it_is_on_with_a_join_token_no_worker_service_is_registered(string args)
    {
        var services = VoraServices(args.Split('|', StringSplitOptions.RemoveEmptyEntries));

        services.Should().NotContain(descriptor => WorkerServices.Contains(descriptor.ServiceType) || WorkerServices.Contains(descriptor.ImplementationType));
        services.Where(descriptor => descriptor.ServiceType == typeof(IHostedService))
            .Should().NotContain(descriptor => descriptor.ImplementationType == typeof(TranscodeWorkerWatchdog));
    }

    [Fact]
    public async Task On_with_a_join_token_registers_the_registry_the_watchdog_and_a_sign_in_of_its_own()
    {
        var services = VoraServices(["--Workers:Enabled=true", "--Workers:JoinToken=a-token"]);

        services.Should().Contain(descriptor => descriptor.ServiceType == typeof(IWorkerRegistry));
        services.Should().Contain(descriptor => descriptor.ServiceType == typeof(IHostedService) && descriptor.ImplementationType == typeof(TranscodeWorkerWatchdog));
        await using var provider = services.BuildServiceProvider();
        var schemes = provider.GetRequiredService<IAuthenticationSchemeProvider>();
        (await schemes.GetSchemeAsync(WorkerJoinTokenHandler.SchemeName)).Should().NotBeNull();
        var defaultScheme = (await schemes.GetDefaultAuthenticateSchemeAsync())?.Name;
        defaultScheme.Should().Be(JwtBearerDefaults.AuthenticationScheme);
    }

    [Fact]
    public async Task Turned_on_without_a_join_token_it_stays_off_and_says_why_once()
    {
        var logs = new CapturedLogs();
        await using var host = factory.WithWorkers(joinToken: null, logs: logs);
        using var admin = Admin(host);
        using var worker = Bearer(host, JoinToken);

        var list = await admin.GetAsync("/api/admin/workers", TestContext.Current.CancellationToken);
        var negotiate = await NegotiateAsync(worker, WorkerProtocol.HubPath);

        list.StatusCode.Should().Be(HttpStatusCode.NotFound);
        negotiate.StatusCode.Should().Be(HttpStatusCode.NotFound);
        host.Services.GetService<IWorkerRegistry>().Should().BeNull();
        logs.From<WorkerHub>().Should().ContainSingle().Which.Should().Match<CapturedLog>(log =>
            log.Level == LogLevel.Warning && log.Message.Contains("Workers__JoinToken is empty", StringComparison.Ordinal));
    }

    private static IServiceCollection VoraServices(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", Args = args });
        builder.AddVoraServices();
        return builder.Services;
    }
}
