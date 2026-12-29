using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Integrations;
using Vora.Application.Settings;
using Vora.Domain.Entities.Integrations;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Integrations;

public class OutgoingWebhookDispatcherTests
{
    private sealed class Receiver(params HttpStatusCode[] answers) : HttpMessageHandler
    {
        private int _calls;

        public List<(HttpRequestMessage Request, string Body)> Received { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Received) Received.Add((request, body));
            var answer = answers[Math.Min(Interlocked.Increment(ref _calls) - 1, answers.Length - 1)];
            return new HttpResponseMessage(answer) { Content = new StringContent(answer == HttpStatusCode.OK ? "" : "busy\nright now") };
        }
    }

    private sealed class HeldReceiver : HttpMessageHandler
    {
        private int _calls;

        public TaskCompletionSource FirstArrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool ThrowFirst { get; init; }
        public ConcurrentQueue<(HttpRequestMessage Request, string Body)> Received { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Received.Enqueue((request, body));
            if (Interlocked.Increment(ref _calls) == 1)
            {
                FirstArrived.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
                if (ThrowFirst) throw new InvalidOperationException("The receiver fell over.");
            }
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class ListLogger : ILogger<OutgoingWebhookDispatcher>
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue(formatter(state, exception));
    }

    private sealed class PlainProtector : IOutgoingWebhookSecretProtector
    {
        public string Protect(string plaintext) => "sealed:" + plaintext;

        public string Unprotect(string ciphertext) =>
            ciphertext.StartsWith("sealed:", StringComparison.Ordinal) ? ciphertext["sealed:".Length..] : throw new System.Security.Cryptography.CryptographicException("not ours");
    }

    private static readonly OutgoingWebhookTimings Quick = new() { RetryDelays = [TimeSpan.Zero, TimeSpan.Zero], AttemptTimeout = TimeSpan.FromSeconds(5) };

    private readonly OutgoingWebhookLog _log = new();
    private readonly IOutgoingWebhookRepository _webhooks = Substitute.For<IOutgoingWebhookRepository>();

    private OutgoingWebhookDispatcher Dispatcher(HttpMessageHandler receiver, ILogger<OutgoingWebhookDispatcher>? logger = null, OutgoingWebhookTimings? timings = null)
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { ServerName = "Den Vora" });
        var services = new ServiceCollection()
            .AddSingleton(settings)
            .AddSingleton(_webhooks)
            .AddSingleton<IOutgoingWebhookSecretProtector, PlainProtector>()
            .AddSingleton(Substitute.For<IPublicMediaQueries>())
            .BuildServiceProvider();
        var http = Substitute.For<IHttpClientFactory>();
        http.CreateClient(OutgoingWebhookDispatcher.HttpClientName).Returns(_ => new HttpClient(receiver, disposeHandler: false));
        return new OutgoingWebhookDispatcher(services.GetRequiredService<IServiceScopeFactory>(), http, _log, timings ?? Quick, TimeProvider.System, logger ?? NullLogger<OutgoingWebhookDispatcher>.Instance);
    }

    private static OutgoingWebhook Hook(OutgoingWebhookFormat format = OutgoingWebhookFormat.Json, params string[] events) => new()
    {
        Name = "Home Assistant",
        Url = "https://hooks.example.test/vora",
        Format = format,
        Events = events.Length == 0 ? [OutgoingWebhookEvents.PlaybackStarted] : events.ToList(),
        SecretCiphertext = "sealed:abc123"
    };

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        for (var i = 0; i < 400; i++)
        {
            if (condition()) return;
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException(what);
    }

    private async Task<OutgoingWebhookDeliveryVM> WaitForDeliveryAsync()
    {
        for (var i = 0; i < 200; i++)
        {
            if (_log.Recent(10).FirstOrDefault() is { } delivery) return delivery;
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException("No delivery was logged.");
    }

    [Fact]
    public async Task A_test_send_is_signed_with_the_webhook_s_secret()
    {
        var receiver = new Receiver(HttpStatusCode.OK);
        var dispatcher = Dispatcher(receiver);

        var delivery = await dispatcher.SendTestAsync(Hook(), TestContext.Current.CancellationToken);

        delivery.Ok.Should().BeTrue();
        delivery.StatusCode.Should().Be(200);
        var (request, body) = receiver.Received.Single();
        request.Headers.GetValues(OutgoingWebhookPayloads.EventHeader).Single().Should().Be("test");
        var timestamp = long.Parse(request.Headers.GetValues(OutgoingWebhookPayloads.TimestampHeader).Single());
        request.Headers.GetValues(OutgoingWebhookPayloads.SignatureHeader).Single().Should().Be(OutgoingWebhookPayloads.Signature("abc123", timestamp, body));
        body.Should().Contain("Den Vora");
    }

    [Fact]
    public async Task A_discord_webhook_is_not_signed()
    {
        var receiver = new Receiver(HttpStatusCode.NoContent);

        await Dispatcher(receiver).SendTestAsync(Hook(OutgoingWebhookFormat.Discord), TestContext.Current.CancellationToken);

        receiver.Received.Single().Request.Headers.Contains(OutgoingWebhookPayloads.SignatureHeader).Should().BeFalse();
    }

    [Fact]
    public async Task A_secret_this_server_can_t_read_is_a_failed_delivery_that_says_so()
    {
        var receiver = new Receiver(HttpStatusCode.OK);
        var hook = Hook();
        hook.SecretCiphertext = "from another server";

        var delivery = await Dispatcher(receiver).SendTestAsync(hook, TestContext.Current.CancellationToken);

        delivery.Ok.Should().BeFalse();
        delivery.Message.Should().Contain("Make a new secret");
        receiver.Received.Should().BeEmpty();
    }

    [Fact]
    public async Task An_event_is_retried_on_a_server_error_and_logged_once_it_lands()
    {
        var receiver = new Receiver(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
        _webhooks.GetAllAsync().Returns([Hook()]);
        var dispatcher = Dispatcher(receiver);
        await dispatcher.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("hello"));

            var delivery = await WaitForDeliveryAsync();

            delivery.Ok.Should().BeTrue();
            delivery.Attempts.Should().Be(2);
            receiver.Received.Should().HaveCount(2);
            receiver.Received.Select(r => r.Request.Headers.GetValues(OutgoingWebhookPayloads.DeliveryHeader).Single()).Distinct().Should().HaveCount(1);
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_client_error_is_not_retried_and_its_answer_is_kept_on_one_line()
    {
        var receiver = new Receiver(HttpStatusCode.BadRequest);
        _webhooks.GetAllAsync().Returns([Hook()]);
        var dispatcher = Dispatcher(receiver);
        await dispatcher.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("hello"));

            var delivery = await WaitForDeliveryAsync();

            delivery.Ok.Should().BeFalse();
            delivery.Attempts.Should().Be(1);
            delivery.StatusCode.Should().Be(400);
            delivery.Message.Should().NotContain("\n").And.Contain("busy");
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Events_nobody_subscribed_to_go_nowhere_and_are_not_wanted_once_the_list_is_loaded()
    {
        var receiver = new Receiver(HttpStatusCode.OK);
        _webhooks.GetAllAsync().Returns([Hook(OutgoingWebhookFormat.Json, OutgoingWebhookEvents.RequestCreated)]);
        var dispatcher = Dispatcher(receiver);
        dispatcher.Wants(OutgoingWebhookEvents.PlaybackStarted).Should().BeTrue();
        await dispatcher.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("nobody listens"));
            dispatcher.Publish(OutgoingWebhookEvents.RequestCreated, new TestEventData("someone listens"));

            var delivery = await WaitForDeliveryAsync();

            delivery.Event.Should().Be(OutgoingWebhookEvents.RequestCreated);
            receiver.Received.Should().ContainSingle();
            dispatcher.Wants(OutgoingWebhookEvents.PlaybackStarted).Should().BeFalse();
            dispatcher.Wants(OutgoingWebhookEvents.RequestCreated).Should().BeTrue();
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task The_list_is_loaded_when_the_dispatcher_starts_so_unwanted_events_are_known_at_once()
    {
        _webhooks.GetAllAsync().Returns([Hook(OutgoingWebhookFormat.Json, OutgoingWebhookEvents.RequestCreated)]);
        var dispatcher = Dispatcher(new Receiver(HttpStatusCode.OK));
        await dispatcher.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            await WaitUntilAsync(() => !dispatcher.Wants(OutgoingWebhookEvents.PlaybackStarted), "The list was never loaded.");

            dispatcher.Wants(OutgoingWebhookEvents.RequestCreated).Should().BeTrue();
            await _webhooks.Received(1).GetAllAsync();
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_changed_list_is_read_again_at_once_and_an_unchanged_one_is_kept()
    {
        var timings = new OutgoingWebhookTimings { RetryDelays = [TimeSpan.Zero], SubscriptionsKeptFor = TimeSpan.FromHours(1) };
        _webhooks.GetAllAsync().Returns([Hook(OutgoingWebhookFormat.Json, OutgoingWebhookEvents.RequestCreated)]);
        var dispatcher = Dispatcher(new Receiver(HttpStatusCode.OK), timings: timings);
        var cancellationToken = TestContext.Current.CancellationToken;

        (await dispatcher.WantsAsync(OutgoingWebhookEvents.MediaWatched, cancellationToken)).Should().BeFalse();
        var reload = new TaskCompletionSource<List<OutgoingWebhook>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _webhooks.GetAllAsync().Returns(_ => reload.Task);
        (await dispatcher.WantsAsync(OutgoingWebhookEvents.MediaWatched, cancellationToken)).Should().BeFalse();

        dispatcher.WebhooksChanged();

        dispatcher.Wants(OutgoingWebhookEvents.UpdateAvailable).Should().BeTrue();
        reload.SetResult([Hook(OutgoingWebhookFormat.Json, OutgoingWebhookEvents.MediaWatched)]);
        (await dispatcher.WantsAsync(OutgoingWebhookEvents.MediaWatched, cancellationToken)).Should().BeTrue();
        (await dispatcher.WantsAsync(OutgoingWebhookEvents.RequestCreated, cancellationToken)).Should().BeFalse();
    }

    [Fact]
    public async Task A_delivery_that_throws_is_logged_and_the_next_one_still_goes()
    {
        var receiver = new HeldReceiver { ThrowFirst = true };
        var logger = new ListLogger();
        _webhooks.GetAllAsync().Returns([Hook()]);
        var dispatcher = Dispatcher(receiver, logger);
        await dispatcher.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("first"));
            await receiver.FirstArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("second"));
            receiver.Release.SetResult();

            var delivery = await WaitForDeliveryAsync();

            delivery.Ok.Should().BeTrue();
            receiver.Received.Should().HaveCount(2);
            logger.Messages.Should().Contain(m => m.Contains("Couldn't deliver the playback.started event"));
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_queued_delivery_uses_the_secret_the_webhook_has_when_it_is_sent()
    {
        var receiver = new HeldReceiver();
        var hook = Hook();
        _webhooks.GetAllAsync().Returns([hook]);
        var dispatcher = Dispatcher(receiver);
        await dispatcher.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("first"));
            await receiver.FirstArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("second"));
            hook.SecretCiphertext = "sealed:newsecret";
            dispatcher.WebhooksChanged();
            receiver.Release.SetResult();

            await WaitUntilAsync(() => receiver.Received.Count == 2, "The second delivery never went.");

            var (second, body) = receiver.Received.Last();
            var timestamp = long.Parse(second.Headers.GetValues(OutgoingWebhookPayloads.TimestampHeader).Single());
            second.Headers.GetValues(OutgoingWebhookPayloads.SignatureHeader).Single().Should().Be(OutgoingWebhookPayloads.Signature("newsecret", timestamp, body));
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Deliveries_queued_for_a_deleted_webhook_are_dropped()
    {
        var receiver = new HeldReceiver();
        var logger = new ListLogger();
        _webhooks.GetAllAsync().Returns([Hook()]);
        var dispatcher = Dispatcher(receiver, logger);
        await dispatcher.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("first"));
            await receiver.FirstArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("second"));
            dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("third"));
            await Task.Delay(250, TestContext.Current.CancellationToken);
            _webhooks.GetAllAsync().Returns([]);
            dispatcher.WebhooksChanged();
            receiver.Release.SetResult();

            await WaitUntilAsync(() => logger.Messages.Any(m => m.Contains("Dropped 2 queued deliveries")), "The queue was never dropped.");

            receiver.Received.Should().ContainSingle();
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_full_queue_drops_its_oldest_delivery_and_says_so()
    {
        var receiver = new HeldReceiver();
        var logger = new ListLogger();
        _webhooks.GetAllAsync().Returns([Hook()]);
        var dispatcher = Dispatcher(receiver, logger);
        await dispatcher.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("first"));
            await receiver.FirstArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            for (var i = 0; i < OutgoingWebhookDispatcher.DeliveryQueueLimit + 1; i++)
            {
                dispatcher.Publish(OutgoingWebhookEvents.PlaybackStarted, new TestEventData("waiting " + i));
            }

            await WaitUntilAsync(() => logger.Messages.Any(m => m.Contains($"has {OutgoingWebhookDispatcher.DeliveryQueueLimit} deliveries waiting")), "No warning about the full queue.");

            receiver.Release.SetResult();
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public void The_log_keeps_the_newest_two_hundred_and_filters_by_webhook()
    {
        var log = new OutgoingWebhookLog();
        var one = Guid.NewGuid();
        var two = Guid.NewGuid();
        for (var i = 0; i < 250; i++)
        {
            log.Record(new OutgoingWebhookDeliveryVM(Guid.NewGuid(), DateTime.UtcNow, i % 2 == 0 ? one : two, "hook", "test", true, 200, "ok", 1, i));
        }

        log.Recent(500).Should().HaveCount(200);
        log.Recent(500, one).Should().OnlyContain(d => d.WebhookId == one);
        log.Latest(two)?.DurationMs.Should().Be(249);
    }
}
