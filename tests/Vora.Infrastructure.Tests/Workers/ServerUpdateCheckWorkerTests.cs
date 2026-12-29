using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Integrations;
using Vora.Application.Updates;
using Vora.Infrastructure.Workers;

namespace Vora.Infrastructure.Tests.Workers;

public class ServerUpdateCheckWorkerTests
{
    private sealed class LatestRelease(string tag) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            var body = $$"""{ "tag_name": "{{tag}}", "html_url": "https://github.com/axufuris/VoraMediaServer/releases/tag/{{tag}}", "draft": false, "prerelease": false }""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private readonly LatestRelease _github = new("v1.8.0");
    private readonly IOutgoingWebhookPublisher _webhooks = Substitute.For<IOutgoingWebhookPublisher>();
    private readonly ServerUpdateState _state = new();
    private readonly ServerUpdateCheckWorker _worker;

    public ServerUpdateCheckWorkerTests()
    {
        var install = new ServerInstall(false, false, Path.GetTempPath(), ServerInstall.DefaultLatestRelease, ServerInstall.DefaultSource, string.Empty);
        var running = new RunningServerVersion("1.7.0");
        var http = Substitute.For<IHttpClientFactory>();
        http.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(_github, disposeHandler: false));
        var checker = new ServerUpdateChecker(http, install, running, _state, TimeProvider.System, NullLogger<ServerUpdateChecker>.Instance);
        _worker = new ServerUpdateCheckWorker(install, checker, _state, running, _webhooks, TimeProvider.System, NullLogger<ServerUpdateCheckWorker>.Instance);
    }

    [Fact]
    public async Task Docker_asks_github_nothing_while_no_webhook_wants_the_event()
    {
        _webhooks.WantsAsync(OutgoingWebhookEvents.UpdateAvailable, Arg.Any<CancellationToken>()).Returns(false);

        await _worker.CheckOnceAsync(TestContext.Current.CancellationToken);

        _github.Calls.Should().Be(0);
        _state.NewerVersion.Should().BeNull();
        _webhooks.DidNotReceive().Publish(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<Guid?>());
    }

    [Fact]
    public async Task Docker_announces_a_newer_release_once_and_remembers_it_for_the_api()
    {
        _webhooks.WantsAsync(OutgoingWebhookEvents.UpdateAvailable, Arg.Any<CancellationToken>()).Returns(true);

        await _worker.CheckOnceAsync(TestContext.Current.CancellationToken);
        await _worker.CheckOnceAsync(TestContext.Current.CancellationToken);

        _github.Calls.Should().Be(2);
        _state.NewerVersion.Should().Be("1.8.0");
        _webhooks.Received(1).Publish(OutgoingWebhookEvents.UpdateAvailable, Arg.Is<UpdateEventData>(d => d.Version == "1.8.0" && d.CurrentVersion == "1.7.0"), null);
    }
}
