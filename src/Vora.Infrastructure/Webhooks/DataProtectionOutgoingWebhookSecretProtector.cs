using Microsoft.AspNetCore.DataProtection;
using Vora.Application.Integrations;

namespace Vora.Infrastructure.Webhooks;

public class DataProtectionOutgoingWebhookSecretProtector(IDataProtectionProvider provider) : IOutgoingWebhookSecretProtector
{
    private const string Purpose = "Vora.Webhooks.OutgoingSecret.v1";

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string Unprotect(string ciphertext) => _protector.Unprotect(ciphertext);
}
