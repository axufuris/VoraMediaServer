using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Logging;
using Vora.Application.Settings;
using Vora.Domain.Entities.Integrations;
using Vora.Domain.Enums;

namespace Vora.Application.Integrations;

public interface IOutgoingWebhookPublisher
{
    void Publish(string eventName, object data, Guid? mediaItemId = null, DateTime? occurredAt = null);

    void WebhooksChanged();

    bool Wants(string eventName);

    Task<bool> WantsAsync(string eventName, CancellationToken cancellationToken = default);

    Task<OutgoingWebhookDeliveryVM> SendTestAsync(OutgoingWebhook webhook, CancellationToken cancellationToken = default);
}

public sealed class OutgoingWebhookTimings
{
    public static readonly OutgoingWebhookTimings Default = new();

    public TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public IReadOnlyList<TimeSpan> RetryDelays { get; init; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(15)];
    public TimeSpan SubscriptionsKeptFor { get; init; } = TimeSpan.FromSeconds(30);
}

public sealed class OutgoingWebhookDispatcher(
    IServiceScopeFactory scopes,
    IHttpClientFactory httpClients,
    IOutgoingWebhookLog log,
    OutgoingWebhookTimings timings,
    TimeProvider clock,
    ILogger<OutgoingWebhookDispatcher> logger) : BackgroundService, IOutgoingWebhookPublisher
{
    public const string HttpClientName = "OutgoingWebhooks";
    public const int DeliveryQueueLimit = 500;

    private const int EventQueueLimit = 2000;
    private const int ResponseSnippetLength = 200;
    private const int LoadAttempts = 3;

    private readonly Channel<PendingEvent> _events = Channel.CreateBounded<PendingEvent>(new BoundedChannelOptions(EventQueueLimit)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true
    });

    private readonly ConcurrentDictionary<Guid, Channel<PendingDelivery>> _deliveries = new();
    private readonly SemaphoreSlim _subscriptionGate = new(1, 1);
    private readonly string _version = ServerVersion.Read(typeof(OutgoingWebhookDispatcher).Assembly).Version;

    private Subscriptions? _subscriptions;
    private long _changes;
    private int _refreshing;
    private CancellationToken _stopping = CancellationToken.None;

    public void Publish(string eventName, object data, Guid? mediaItemId = null, DateTime? occurredAt = null) =>
        _events.Writer.TryWrite(new PendingEvent(eventName, data, mediaItemId, occurredAt ?? clock.GetUtcNow().UtcDateTime));

    public void WebhooksChanged()
    {
        Interlocked.Increment(ref _changes);
        RefreshInBackground();
    }

    public bool Wants(string eventName)
    {
        var current = _subscriptions;
        if (!IsFresh(current)) RefreshInBackground();
        if (current == null || current.Version != Interlocked.Read(ref _changes)) return true;
        return current.Targets.Any(t => t.Events.Contains(eventName));
    }

    public async Task<bool> WantsAsync(string eventName, CancellationToken cancellationToken = default) =>
        (await SubscriptionsAsync(cancellationToken)).Targets.Any(t => t.Events.Contains(eventName));

    public async Task<OutgoingWebhookDeliveryVM> SendTestAsync(OutgoingWebhook webhook, CancellationToken cancellationToken = default)
    {
        var server = await ServerAsync(cancellationToken);
        var envelope = new OutgoingWebhookEnvelope
        {
            Event = OutgoingWebhookEvents.Test,
            Id = Guid.NewGuid(),
            OccurredAt = clock.GetUtcNow().UtcDateTime,
            Server = server,
            Data = new TestEventData($"This is a test from {server.Name}. Webhook \"{webhook.Name}\" is set up.")
        };
        var target = TargetFor(webhook);
        if (target == null)
        {
            var refused = new OutgoingWebhookDeliveryVM(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, webhook.Id, webhook.Name, envelope.Event, false, null, "The address can't be read. Edit the webhook and enter it again.", 0, 0);
            log.Record(refused);
            return refused;
        }
        return await DeliverAsync(target, envelope, 1, cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        try
        {
            await SubscriptionsAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't load the outgoing webhooks; trying again when an event comes.");
        }

        try
        {
            await foreach (var pending in _events.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await RouteAsync(pending, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Couldn't prepare the {Event} webhook.", pending.Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task RouteAsync(PendingEvent pending, CancellationToken cancellationToken)
    {
        var subscriptions = await SubscriptionsAsync(cancellationToken);
        var targets = subscriptions.Targets.Where(t => t.Events.Contains(pending.Name)).ToList();
        if (targets.Count == 0) return;

        ApiMediaVM? media = null;
        if (pending.MediaItemId is { } mediaItemId)
        {
            using var scope = scopes.CreateScope();
            media = (await scope.ServiceProvider.GetRequiredService<IPublicMediaQueries>().GetAsync([mediaItemId])).FirstOrDefault();
        }

        var envelope = new OutgoingWebhookEnvelope
        {
            Event = pending.Name,
            Id = Guid.NewGuid(),
            OccurredAt = pending.OccurredAt,
            Server = subscriptions.Server,
            Media = media,
            Data = pending.Data
        };

        foreach (var target in targets)
        {
            QueueFor(target.Id, target.Name).Writer.TryWrite(new PendingDelivery(target.Id, envelope));
        }
    }

    private Channel<PendingDelivery> QueueFor(Guid webhookId, string webhookName) =>
        _deliveries.GetOrAdd(webhookId, newId =>
        {
            var queue = Channel.CreateBounded<PendingDelivery>(new BoundedChannelOptions(DeliveryQueueLimit)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true
            }, dropped => logger.LogWarning(
                "Webhook {Name} has {Limit} deliveries waiting, so the oldest, a {Event} event, was dropped.",
                LogValue.SingleLine(webhookName), DeliveryQueueLimit, dropped.Envelope.Event));
            _ = Task.Run(() => DrainAsync(newId, queue, _stopping));
            return queue;
        });

    private async Task DrainAsync(Guid webhookId, Channel<PendingDelivery> queue, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var delivery in queue.Reader.ReadAllAsync(cancellationToken))
            {
                try
                {
                    var target = (await SubscriptionsAsync(cancellationToken)).Targets.FirstOrDefault(t => t.Id == webhookId);
                    if (target == null)
                    {
                        Retire(webhookId, queue);
                        return;
                    }
                    if (!target.Events.Contains(delivery.Envelope.Event)) continue;

                    await DeliverAsync(target, delivery.Envelope, timings.RetryDelays.Count + 1, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Couldn't deliver the {Event} event to webhook {WebhookId}.", delivery.Envelope.Event, webhookId);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void Retire(Guid webhookId, Channel<PendingDelivery> queue)
    {
        _deliveries.TryRemove(new KeyValuePair<Guid, Channel<PendingDelivery>>(webhookId, queue));
        queue.Writer.TryComplete();
        var dropped = 1;
        while (queue.Reader.TryRead(out _)) dropped++;
        logger.LogInformation("Dropped {Count} queued deliveries for webhook {WebhookId}, which was deleted or turned off.", dropped, webhookId);
    }

    private async Task<OutgoingWebhookDeliveryVM> DeliverAsync(WebhookTarget target, OutgoingWebhookEnvelope envelope, int maxAttempts, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var body = OutgoingWebhookPayloads.Body(target.Format, envelope);
        int? status = null;
        var message = string.Empty;
        var ok = false;
        var attempts = 0;

        if (target.SecretUnreadable)
        {
            message = "The signing secret can't be read with this server's keys. Make a new secret.";
        }
        else
        {
            while (attempts < maxAttempts)
            {
                attempts++;
                var outcome = await SendOnceAsync(target, envelope, body, cancellationToken);
                status = outcome.Status;
                message = outcome.Message;
                ok = outcome.Ok;
                if (ok || !outcome.WorthRetrying || attempts >= maxAttempts) break;

                await Task.Delay(timings.RetryDelays[Math.Min(attempts - 1, timings.RetryDelays.Count - 1)], clock, cancellationToken);
            }
        }

        stopwatch.Stop();
        var delivery = new OutgoingWebhookDeliveryVM(
            Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, target.Id, target.Name, envelope.Event, ok, status, message, attempts, stopwatch.ElapsedMilliseconds);
        log.Record(delivery);

        if (!ok && envelope.Event != OutgoingWebhookEvents.Test)
        {
            logger.LogWarning("Webhook {Name} didn't take the {Event} event after {Attempts} tries: {Message}", LogValue.SingleLine(target.Name), envelope.Event, attempts, LogValue.SingleLine(message));
        }
        return delivery;
    }

    private async Task<SendOutcome> SendOnceAsync(WebhookTarget target, OutgoingWebhookEnvelope envelope, string body, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timings.AttemptTimeout);

        using var request = new HttpRequestMessage(HttpMethod.Post, target.Url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        var timestamp = clock.GetUtcNow().ToUnixTimeSeconds();
        request.Headers.UserAgent.ParseAdd($"Vora/{UserAgentVersion()}");
        request.Headers.Add(OutgoingWebhookPayloads.EventHeader, envelope.Event);
        request.Headers.Add(OutgoingWebhookPayloads.DeliveryHeader, envelope.Id.ToString());
        request.Headers.Add(OutgoingWebhookPayloads.TimestampHeader, timestamp.ToString(CultureInfo.InvariantCulture));
        if (target.Secret is { Length: > 0 } secret)
        {
            request.Headers.Add(OutgoingWebhookPayloads.SignatureHeader, OutgoingWebhookPayloads.Signature(secret, timestamp, body));
        }

        try
        {
            using var response = await httpClients.CreateClient(HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var code = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                return new SendOutcome(true, code, $"{code} {response.ReasonPhrase}".Trim(), false);
            }

            var snippet = await SnippetAsync(response, timeout.Token);
            var retry = response.StatusCode == HttpStatusCode.TooManyRequests || code >= 500;
            return new SendOutcome(false, code, $"{code} {response.ReasonPhrase}{(snippet.Length > 0 ? ": " + snippet : string.Empty)}".Trim(), retry);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new SendOutcome(false, null, $"No answer within {timings.AttemptTimeout.TotalSeconds:0} seconds.", true);
        }
        catch (HttpRequestException ex)
        {
            return new SendOutcome(false, null, ex.Message, true);
        }
    }

    private static async Task<string> SnippetAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            var line = LogValue.SingleLine(text).Trim();
            return line.Length > ResponseSnippetLength ? line[..ResponseSnippetLength] + "…" : line;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return string.Empty;
        }
    }

    private string UserAgentVersion() =>
        new string(_version.Where(c => char.IsLetterOrDigit(c) || c is '.' or '-').ToArray()) is { Length: > 0 } clean ? clean : "unknown";

    private bool IsFresh([NotNullWhen(true)] Subscriptions? current) =>
        current != null
        && current.Version == Interlocked.Read(ref _changes)
        && current.LoadedAt + timings.SubscriptionsKeptFor > clock.GetUtcNow();

    private void RefreshInBackground()
    {
        if (Interlocked.Exchange(ref _refreshing, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await SubscriptionsAsync(_stopping);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Couldn't load the outgoing webhooks.");
            }
            finally
            {
                Volatile.Write(ref _refreshing, 0);
            }
        });
    }

    private async Task<Subscriptions> SubscriptionsAsync(CancellationToken cancellationToken)
    {
        var current = _subscriptions;
        if (IsFresh(current)) return current;

        await _subscriptionGate.WaitAsync(cancellationToken);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                current = _subscriptions;
                if (IsFresh(current)) return current;

                var version = Interlocked.Read(ref _changes);
                var loaded = await LoadAsync(version);
                if (version == Interlocked.Read(ref _changes))
                {
                    _subscriptions = loaded;
                    return loaded;
                }
                if (attempt >= LoadAttempts) return loaded;
            }
        }
        finally
        {
            _subscriptionGate.Release();
        }
    }

    private async Task<Subscriptions> LoadAsync(long version)
    {
        using var scope = scopes.CreateScope();
        var webhooks = await scope.ServiceProvider.GetRequiredService<IOutgoingWebhookRepository>().GetAllAsync();
        var server = await ServerAsync(scope.ServiceProvider);
        var targets = new List<WebhookTarget>();
        foreach (var webhook in webhooks.Where(w => w.IsEnabled))
        {
            if (TargetFor(webhook, scope.ServiceProvider) is { } target) targets.Add(target);
        }
        return new Subscriptions(clock.GetUtcNow(), version, server, targets);
    }

    private WebhookTarget? TargetFor(OutgoingWebhook webhook)
    {
        using var scope = scopes.CreateScope();
        return TargetFor(webhook, scope.ServiceProvider);
    }

    private WebhookTarget? TargetFor(OutgoingWebhook webhook, IServiceProvider services)
    {
        if (!Uri.TryCreate(webhook.Url, UriKind.Absolute, out var url))
        {
            logger.LogWarning("Webhook {Name} has an address that can't be read, so nothing is sent to it.", LogValue.SingleLine(webhook.Name));
            return null;
        }

        string? secret = null;
        var unreadable = false;
        if (webhook.Format == OutgoingWebhookFormat.Json)
        {
            try
            {
                secret = services.GetRequiredService<IOutgoingWebhookSecretProtector>().Unprotect(webhook.SecretCiphertext);
            }
            catch (CryptographicException)
            {
                unreadable = true;
                logger.LogWarning("The signing secret of webhook {Name} can't be read with this server's keys. Make a new secret.", LogValue.SingleLine(webhook.Name));
            }
        }

        return new WebhookTarget(webhook.Id, webhook.Name, url, webhook.Format, (webhook.Events ?? []).ToHashSet(StringComparer.Ordinal), secret, unreadable);
    }

    private async Task<OutgoingWebhookServer> ServerAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var scope = scopes.CreateScope();
        return await ServerAsync(scope.ServiceProvider);
    }

    private async Task<OutgoingWebhookServer> ServerAsync(IServiceProvider services)
    {
        var settings = await services.GetRequiredService<ISystemSettingsRepository>().GetSettingsAsync();
        return new OutgoingWebhookServer(settings.ServerId.ToString(), settings.ServerName, _version);
    }

    private sealed record PendingEvent(string Name, object Data, Guid? MediaItemId, DateTime OccurredAt);

    private sealed record PendingDelivery(Guid WebhookId, OutgoingWebhookEnvelope Envelope);

    private sealed record WebhookTarget(Guid Id, string Name, Uri Url, OutgoingWebhookFormat Format, HashSet<string> Events, string? Secret, bool SecretUnreadable);

    private sealed record Subscriptions(DateTimeOffset LoadedAt, long Version, OutgoingWebhookServer Server, List<WebhookTarget> Targets);

    private sealed record SendOutcome(bool Ok, int? Status, string Message, bool WorthRetrying);
}

public interface IOutgoingWebhookLog
{
    void Record(OutgoingWebhookDeliveryVM delivery);

    IReadOnlyList<OutgoingWebhookDeliveryVM> Recent(int limit, Guid? webhookId = null);

    OutgoingWebhookDeliveryVM? Latest(Guid webhookId);
}

public sealed class OutgoingWebhookLog : IOutgoingWebhookLog
{
    private const int Capacity = 200;

    private readonly Lock _gate = new();
    private readonly LinkedList<OutgoingWebhookDeliveryVM> _entries = new();

    public void Record(OutgoingWebhookDeliveryVM delivery)
    {
        lock (_gate)
        {
            _entries.AddFirst(delivery);
            while (_entries.Count > Capacity)
            {
                _entries.RemoveLast();
            }
        }
    }

    public IReadOnlyList<OutgoingWebhookDeliveryVM> Recent(int limit, Guid? webhookId = null)
    {
        lock (_gate)
        {
            return _entries
                .Where(e => webhookId == null || e.WebhookId == webhookId)
                .Take(Math.Clamp(limit, 1, Capacity))
                .ToList();
        }
    }

    public OutgoingWebhookDeliveryVM? Latest(Guid webhookId)
    {
        lock (_gate)
        {
            return _entries.FirstOrDefault(e => e.WebhookId == webhookId);
        }
    }
}
