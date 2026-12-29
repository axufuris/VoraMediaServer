using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Vora.Application.Logging;
using Vora.Domain.Entities.Integrations;
using Vora.Domain.Enums;

namespace Vora.Application.Integrations;

public interface IOutgoingWebhookRepository
{
    Task<List<OutgoingWebhook>> GetAllAsync();

    Task<OutgoingWebhook?> GetAsync(Guid id);

    Task AddAsync(OutgoingWebhook webhook);

    Task UpdateAsync(OutgoingWebhook webhook);

    Task<bool> DeleteAsync(Guid id);
}

public interface IOutgoingWebhookSecretProtector
{
    string Protect(string plaintext);

    string Unprotect(string ciphertext);
}

public interface IOutgoingWebhookManager
{
    Task<List<OutgoingWebhookVM>> GetWebhooksAsync();

    Task<IntegrationResult<CreatedOutgoingWebhookVM>> CreateAsync(SaveOutgoingWebhookRequest request);

    Task<IntegrationResult<OutgoingWebhookVM>> UpdateAsync(Guid id, SaveOutgoingWebhookRequest request);

    Task<OutgoingWebhookSecretVM?> RegenerateSecretAsync(Guid id);

    Task<bool> DeleteAsync(Guid id);

    Task<OutgoingWebhookDeliveryVM?> SendTestAsync(Guid id, CancellationToken cancellationToken = default);

    IReadOnlyList<OutgoingWebhookDeliveryVM> GetDeliveries(int limit, Guid? webhookId);
}

public class OutgoingWebhookManager(
    IOutgoingWebhookRepository webhooks,
    IOutgoingWebhookSecretProtector secrets,
    IOutgoingWebhookPublisher publisher,
    IOutgoingWebhookLog log,
    ILogger<OutgoingWebhookManager> logger) : IOutgoingWebhookManager
{
    public const int MaxNameLength = 128;
    public const int MaxUrlLength = 2048;

    private const int SecretBytes = 32;

    public async Task<List<OutgoingWebhookVM>> GetWebhooksAsync() =>
        (await webhooks.GetAllAsync())
            .OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase)
            .Select(w => OutgoingWebhookVM.From(w, log.Latest(w.Id)))
            .ToList();

    public async Task<IntegrationResult<CreatedOutgoingWebhookVM>> CreateAsync(SaveOutgoingWebhookRequest request)
    {
        var invalid = Validate(request);
        if (invalid != null) return IntegrationResult<CreatedOutgoingWebhookVM>.Invalid(invalid);

        var secret = NewSecret();
        var webhook = new OutgoingWebhook { SecretCiphertext = secrets.Protect(secret) };
        Apply(webhook, request);
        await webhooks.AddAsync(webhook);
        publisher.WebhooksChanged();

        logger.LogInformation("Outgoing webhook {Name} was added for {Events}.", LogValue.SingleLine(webhook.Name), string.Join(", ", webhook.Events));
        return IntegrationResult<CreatedOutgoingWebhookVM>.Ok(new CreatedOutgoingWebhookVM { Webhook = OutgoingWebhookVM.From(webhook, null), Secret = secret });
    }

    public async Task<IntegrationResult<OutgoingWebhookVM>> UpdateAsync(Guid id, SaveOutgoingWebhookRequest request)
    {
        var webhook = await webhooks.GetAsync(id);
        if (webhook == null) return IntegrationResult<OutgoingWebhookVM>.Missing();

        var invalid = Validate(request);
        if (invalid != null) return IntegrationResult<OutgoingWebhookVM>.Invalid(invalid);

        Apply(webhook, request);
        await webhooks.UpdateAsync(webhook);
        publisher.WebhooksChanged();
        return IntegrationResult<OutgoingWebhookVM>.Ok(OutgoingWebhookVM.From(webhook, log.Latest(webhook.Id)));
    }

    public async Task<OutgoingWebhookSecretVM?> RegenerateSecretAsync(Guid id)
    {
        var webhook = await webhooks.GetAsync(id);
        if (webhook == null) return null;

        var secret = NewSecret();
        webhook.SecretCiphertext = secrets.Protect(secret);
        await webhooks.UpdateAsync(webhook);
        publisher.WebhooksChanged();
        logger.LogInformation("Outgoing webhook {Name} has a new signing secret.", LogValue.SingleLine(webhook.Name));
        return new OutgoingWebhookSecretVM { Secret = secret };
    }

    public async Task<bool> DeleteAsync(Guid id)
    {
        var deleted = await webhooks.DeleteAsync(id);
        if (deleted) publisher.WebhooksChanged();
        return deleted;
    }

    public async Task<OutgoingWebhookDeliveryVM?> SendTestAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var webhook = await webhooks.GetAsync(id);
        if (webhook == null) return null;

        return await publisher.SendTestAsync(webhook, cancellationToken);
    }

    public IReadOnlyList<OutgoingWebhookDeliveryVM> GetDeliveries(int limit, Guid? webhookId) => log.Recent(limit, webhookId);

    private static string NewSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(SecretBytes));

    private static void Apply(OutgoingWebhook webhook, SaveOutgoingWebhookRequest request)
    {
        webhook.Name = request.Name.Trim();
        webhook.Url = request.Url.Trim();
        webhook.Format = request.Format;
        webhook.Events = Entries(request.Events).Distinct(StringComparer.Ordinal).OrderBy(e => e, StringComparer.Ordinal).ToList();
        webhook.IsEnabled = request.IsEnabled;
    }

    private static List<string> Entries(IEnumerable<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToList();

    private static string? Validate(SaveOutgoingWebhookRequest request)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0) return "Give the webhook a name.";
        if (name.Length > MaxNameLength) return $"A webhook's name can be at most {MaxNameLength} characters.";

        var url = request.Url?.Trim() ?? string.Empty;
        if (url.Length > MaxUrlLength) return $"The address can be at most {MaxUrlLength} characters.";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return "Enter the full address to send to, starting with http:// or https://.";
        }
        if (!string.IsNullOrEmpty(uri.UserInfo)) return "Put no user name or password in the address.";

        var events = Entries(request.Events);
        if (events.Count == 0) return "Choose at least one event to send.";
        var unknown = events.FirstOrDefault(e => !OutgoingWebhookEvents.IsKnown(e));
        if (unknown != null) return $"\"{unknown}\" is not an event this server sends.";

        return null;
    }
}

public class SaveOutgoingWebhookRequest
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public OutgoingWebhookFormat Format { get; set; } = OutgoingWebhookFormat.Json;
    public List<string>? Events { get; set; } = new();
    public bool IsEnabled { get; set; } = true;
}

public class OutgoingWebhookVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public OutgoingWebhookFormat Format { get; set; }
    public List<string> Events { get; set; } = new();
    public bool IsEnabled { get; set; }
    public DateTime CreatedAt { get; set; }
    public OutgoingWebhookDeliveryVM? LastDelivery { get; set; }

    public static OutgoingWebhookVM From(OutgoingWebhook webhook, OutgoingWebhookDeliveryVM? lastDelivery) => new()
    {
        Id = webhook.Id,
        Name = webhook.Name,
        Url = webhook.Url,
        Format = webhook.Format,
        Events = webhook.Events.ToList(),
        IsEnabled = webhook.IsEnabled,
        CreatedAt = webhook.CreatedAt,
        LastDelivery = lastDelivery
    };
}

public class CreatedOutgoingWebhookVM
{
    public OutgoingWebhookVM Webhook { get; set; } = new();
    public string Secret { get; set; } = string.Empty;
}

public class OutgoingWebhookSecretVM
{
    public string Secret { get; set; } = string.Empty;
}

public sealed record OutgoingWebhookDeliveryVM(
    Guid Id,
    DateTime At,
    Guid WebhookId,
    string WebhookName,
    string Event,
    bool Ok,
    int? StatusCode,
    string Message,
    int Attempts,
    long DurationMs);
