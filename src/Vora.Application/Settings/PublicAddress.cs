using Vora.Domain.Entities.Settings;

namespace Vora.Application.Settings;

public static class PublicAddress
{
    public static string ForSignIn(ServerSetting? settings, string requestOrigin) =>
        Clean(settings?.PublicBaseUrl)
        ?? Clean(settings?.EmailPublicBaseUrl)
        ?? ForRemoteAccess(settings)
        ?? requestOrigin.Trim().TrimEnd('/');

    public static string? ForEmail(ServerSetting settings, string? requestOrigin = null) =>
        Clean(settings.EmailPublicBaseUrl)
        ?? Clean(settings.PublicBaseUrl)
        ?? ForRemoteAccess(settings)
        ?? Clean(requestOrigin);

    public static string? ForRemoteAccess(ServerSetting? settings) =>
        settings is { EnableRemoteAccess: true } ? WithScheme(settings.RemoteAccessExternalUrl) : null;

    public static string? WithScheme(string? address)
    {
        var cleaned = Clean(address);
        if (cleaned is null) return null;
        var hasScheme = cleaned.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || cleaned.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        return hasScheme ? cleaned : "https://" + cleaned;
    }

    private static string? Clean(string? address)
    {
        var trimmed = address?.Trim().TrimEnd('/');
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
