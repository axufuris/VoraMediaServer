using System.Net.Mail;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.Catalog;

internal static class WikimediaContact
{
    public const string SettingKey = "contact";
    public const string Default = "https://github.com/axufuris/VoraMediaServer";
    private const int Longest = 200;

    public static PluginSettingDefinitionDto Setting(string service) => new()
    {
        Key = SettingKey,
        Label = "Contact",
        DefaultValue = Default,
        Placeholder = Default,
        Description = $"Wikimedia, which runs {service}, asks programs to say how someone can be reached if they cause trouble, and answers them more often in return. Vora's own page is filled in, so you don't have to change anything. To be reached yourself, enter a web address or an email address. It is sent with every look-up."
    };

    public static async Task<CatalogRequest> WithContactAsync(this CatalogClient client, CatalogRequest request) =>
        request with { Contact = Usable(await client.SettingAsync(SettingKey)) ?? Default };

    public static Task<PluginConnectionTestResult> TestWithContactAsync(this CatalogClient client, CatalogRequest request, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken)
    {
        var entered = settings.GetValueOrDefault(SettingKey);
        var contact = Usable(entered);
        return contact == null && !string.IsNullOrWhiteSpace(entered)
            ? Task.FromResult(PluginConnectionTestResult.Fail("Enter a full web address, such as https://example.com, or an email address as the contact."))
            : client.TestAsync(request with { Contact = contact ?? Default }, cancellationToken);
    }

    private static string? Usable(string? entered)
    {
        if (entered?.Trim() is not { Length: > 0 and <= Longest } contact || contact.Any(letter => letter is <= ' ' or > '~' or '(' or ')' or '\\')) return null;
        var isWebAddress = Uri.TryCreate(contact, UriKind.Absolute, out var address) && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps);
        return isWebAddress || MailAddress.TryCreate(contact, out _) ? contact : null;
    }
}
