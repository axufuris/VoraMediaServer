extern alias worker;

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Vora.Api.Tests.Infra;
using Vora.Application.Settings;
using Vora.Application.Workers.ViewModels;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Workers;
using Vora.Transcoding.Workers;
using worker::Vora.Worker.Connection;

namespace Vora.Api.Tests.Workers;

internal sealed class ManualClock : TimeProvider
{
    private long _ticks = DateTimeOffset.UtcNow.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}

internal static class WorkerTestKit
{
    public const string JoinToken = "join-token-for-the-worker-tests-0123456789";
    public const string IntelNode = "/dev/dri/renderD128";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static string ServerVersionText => ServerVersion.Read(typeof(Program).Assembly).Version;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static WebApplicationFactory<Program> WithWorkers(
        this VoraApiTestFactory factory,
        string? joinToken,
        ManualClock? clock = null,
        CapturedLogs? logs = null,
        bool dispatch = false,
        ServerSetting? settings = null) => factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Workers:Enabled", "true");
            if (joinToken is not null) builder.UseSetting("Workers:JoinToken", joinToken);
            if (dispatch) builder.UseSetting("Workers:Dispatch", "true");
            builder.ConfigureTestServices(services =>
            {
                if (clock is not null)
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(clock);
                }
                if (logs is not null) services.AddSingleton<ILoggerProvider>(logs);
                if (settings is not null)
                {
                    var repository = Substitute.For<ISystemSettingsRepository>();
                    repository.GetSettingsAsync().Returns(settings);
                    services.RemoveAll<ISystemSettingsRepository>();
                    services.AddScoped(_ => repository);
                }
                if (!string.IsNullOrWhiteSpace(joinToken)) services.AddHostedService<TranscodeWorkerWatchdog>();
            });
        });

    public static SignalRServerLink Link(WebApplicationFactory<Program> host, string joinToken, string? workerVersion = null) =>
        new(new Uri(host.Server.BaseAddress, WorkerProtocol.HubPath), joinToken, options =>
        {
            options.HttpMessageHandlerFactory = _ => host.Server.CreateHandler();
            options.Transports = HttpTransportType.LongPolling;
        }, workerVersion);

    public static WorkerRegistration Registration(string? version = null, int protocol = WorkerProtocol.Version, string name = "node-a") => new(
        name,
        version ?? ServerVersionText,
        protocol,
        [new WorkerGpu(IntelNode, "Intel UHD Graphics 770", GpuVendor.Intel)],
        [new WorkerAccelerator(HardwareAccelerationType.QuickSync, IntelNode, GpuVendor.Intel, EncodesHdr: true, HasVulkanInterop: false)],
        MaxGpuTranscodes: 2,
        MaxCpuTranscodes: 0,
        PathMappings: ["/media => /mnt/media"]);

    public static HttpClient Bearer(WebApplicationFactory<Program> host, string token)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static HttpClient Admin(WebApplicationFactory<Program> host) =>
        Bearer(host, JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true));

    public static HttpClient User(WebApplicationFactory<Program> host) =>
        Bearer(host, JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid()));

    public static async Task<List<WorkerVM>> ListAsync(HttpClient admin) =>
        await admin.GetFromJsonAsync<List<WorkerVM>>("/api/admin/workers", Json, Ct) ?? [];

    public static Task<HttpResponseMessage> NegotiateAsync(HttpClient client, string hubPath) =>
        client.PostAsync($"{hubPath}/negotiate?negotiateVersion=1", null, Ct);

    public static readonly TimeSpan EventuallyLimit = TimeSpan.FromMinutes(4);

    public static async Task EventuallyAsync(Func<Task<bool>> condition, string what, Func<string>? seen = null)
    {
        var deadline = DateTime.UtcNow + EventuallyLimit;
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Waited {EventuallyLimit.TotalSeconds:0} s for {what}.{(seen is null ? string.Empty : "\n" + seen())}");
            await Task.Delay(50, Ct);
        }
    }
}
