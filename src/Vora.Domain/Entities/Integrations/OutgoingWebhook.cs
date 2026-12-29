using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Integrations;

public class OutgoingWebhook
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public OutgoingWebhookFormat Format { get; set; } = OutgoingWebhookFormat.Json;
    public List<string> Events { get; set; } = new();
    public string SecretCiphertext { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
