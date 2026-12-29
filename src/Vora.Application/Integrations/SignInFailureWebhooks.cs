using Microsoft.Extensions.Caching.Memory;

namespace Vora.Application.Integrations;

public interface ISignInFailureWebhooks
{
    void Report(string? login, string? address);
}

public sealed class SignInFailureWebhooks(IOutgoingWebhookPublisher publisher, IMemoryCache cache) : ISignInFailureWebhooks
{
    public const int MaxLoginLength = 256;

    public static readonly TimeSpan QuietFor = TimeSpan.FromMinutes(1);

    public void Report(string? login, string? address)
    {
        if (!publisher.Wants(OutgoingWebhookEvents.SignInFailed)) return;

        var shown = Shown(login);
        var key = $"sign-in-failed:{address}:{shown.ToLowerInvariant()}";
        if (cache.TryGetValue(key, out _)) return;
        cache.Set(key, true, QuietFor);

        publisher.Publish(OutgoingWebhookEvents.SignInFailed, new SignInFailedData(shown, address));
    }

    public static string Shown(string? login)
    {
        var text = new string((login ?? string.Empty).Trim().Where(c => !char.IsControl(c)).ToArray());
        return text.Length > MaxLoginLength ? text[..MaxLoginLength] : text;
    }
}
