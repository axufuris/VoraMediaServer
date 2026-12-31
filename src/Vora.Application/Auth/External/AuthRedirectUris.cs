namespace Vora.Application.Auth.External;

public static class AuthRedirectUris
{
    public static string Callback(string baseUrl, string slug) => $"{baseUrl}/api/auth/oidc/{slug}/callback";
}
