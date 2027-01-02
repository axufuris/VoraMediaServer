using System.Net;

namespace Vora.Plugins.Providers.RequestServers;

internal sealed record RequestServerRedirect(Uri SentTo, Uri Target)
{
    private const string HomeAddress = "home network address and port";
    private static readonly string[] AuthentikPaths = ["/outpost.goauthentik.io", "/application/o/", "/if/flow/"];
    private static readonly string[] SignInWords = ["login", "signin", "sign-in", "sign_in", "sso", "oauth", "oauth2", "authorize", "authelia"];

    public static RequestServerRedirect? Of(HttpResponseMessage response)
    {
        if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)) return null;
        if (response.RequestMessage?.RequestUri is not { } sentTo || response.Headers.Location is not { } location) return null;
        return Uri.TryCreate(sentTo, location, out var target) && target.Scheme is "http" or "https" ? new RequestServerRedirect(sentTo, target) : null;
    }

    public string From => Place(SentTo);
    public string To => Place(Target);
    public bool IsAuthentik => AuthentikPaths.Any(path => Target.AbsolutePath.StartsWith(path, StringComparison.OrdinalIgnoreCase));
    public bool IsSignIn => IsAuthentik || IsSignInHost || Target.AbsolutePath.Split('/', '.').Any(part => SignInWords.Contains(part, StringComparer.OrdinalIgnoreCase));
    public bool StaysOnItsHost => string.Equals(SentTo.IdnHost, Target.IdnHost, StringComparison.OrdinalIgnoreCase) && (SentTo.Scheme == Target.Scheme || Target.Scheme == "https");

    private bool IsSignInHost => Target.IdnHost.EndsWith(".cloudflareaccess.com", StringComparison.OrdinalIgnoreCase) || Target.IdnHost.StartsWith("auth.", StringComparison.OrdinalIgnoreCase) || Target.IdnHost.StartsWith("login.", StringComparison.OrdinalIgnoreCase);

    public string Explain(string serverName)
    {
        if (IsSignIn) return $"{(IsAuthentik ? "An authentik sign-in page" : "A sign-in page")} is in front of {serverName}: Vora asked {From} and was sent to {To}. Use {serverName}'s {HomeAddress}, or let its /api path through without a sign-in.";
        var sent = $"{From} sent Vora on to {To}.";
        if (StaysOnItsHost && SentTo.Scheme != Target.Scheme && SentTo.AbsolutePath == Target.AbsolutePath) return $"{sent} Choose HTTPS and port {Target.Port}.";
        if (StaysOnItsHost && SentTo.Scheme == Target.Scheme && SentTo.Port == Target.Port && UrlBase() is { } urlBase) return $"{sent} {(urlBase.Length == 0 ? "Leave the URL base empty." : $"Set the URL base to {urlBase}.")}";
        return $"{sent} Check the host, port, SSL and URL base, or use {serverName}'s {HomeAddress}.";
    }

    private string? UrlBase()
    {
        var api = SentTo.AbsolutePath.IndexOf("/api", StringComparison.Ordinal);
        if (api < 0) return null;
        var call = SentTo.AbsolutePath[api..];
        return Target.AbsolutePath != SentTo.AbsolutePath && Target.AbsolutePath.EndsWith(call, StringComparison.Ordinal) ? RequestServerHttp.Shorten(Target.AbsolutePath[..^call.Length]) : null;
    }

    private static string Place(Uri address) => RequestServerHttp.Shorten($"{address.IdnHost}{(address.IsDefaultPort ? string.Empty : $":{address.Port}")}{address.AbsolutePath}");
}
