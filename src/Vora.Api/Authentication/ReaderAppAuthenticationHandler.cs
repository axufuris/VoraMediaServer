using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Vora.Api.Extensions;
using Vora.Application.ReaderApps;
using Vora.Application.Settings;

namespace Vora.Api.Authentication;

public sealed class ReaderAppAttempts : AddressAttempts;

public sealed class ReaderAppAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    ReaderAppAttempts attempts,
    IOptions<ForwardedHeadersConfigOptions> forwarding,
    IReaderAppKeyManager keys) : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    public const string SchemeName = "ReaderApp";
    public const string PolicyName = "ReaderApp";
    public const string KoreaderKeyHeader = "x-auth-key";

    private const string UnknownAddress = "unknown";

    private bool _isOff;
    private bool _isBlocked;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!await keys.IsOnAsync())
        {
            _isOff = true;
            return AuthenticateResult.NoResult();
        }
        if (PresentedDigest() is not { } digest) return AuthenticateResult.NoResult();

        var address = Context.GetCallerAddress(forwarding.Value);
        var attemptKey = address ?? UnknownAddress;
        if (attempts.IsBlocked(attemptKey))
        {
            _isBlocked = true;
            return AuthenticateResult.NoResult();
        }

        if (await keys.AuthenticateAsync(digest, address, Context.RequestAborted) is { } claims)
        {
            return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
        }

        if (attempts.Failed(attemptKey))
        {
            Logger.LogWarning("Refused reading apps from {Address} for up to {Minutes} minutes after {Attempts} unknown keys.", attemptKey, AddressAttempts.Window.TotalMinutes, AddressAttempts.PermitLimit);
        }
        return AuthenticateResult.NoResult();
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (_isOff)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        Response.StatusCode = _isBlocked ? StatusCodes.Status429TooManyRequests : StatusCodes.Status401Unauthorized;
        if (!_isBlocked) Response.Headers.WWWAuthenticate = "Basic realm=\"Vora\", charset=\"UTF-8\"";
        return Response.WriteAsJsonAsync(new
        {
            code = 2001,
            message = _isBlocked ? "Too many wrong keys from this address. Try again later." : "Use a reading app key from your profile's settings in Vora as the password."
        });
    }

    private string? PresentedDigest()
    {
        if (Request.Headers[KoreaderKeyHeader].ToString() is { Length: > 0 } digest) return digest;
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header)
            || !"Basic".Equals(header.Scheme, StringComparison.OrdinalIgnoreCase)
            || header.Parameter is not { Length: > 0 and < 2000 } parameter)
        {
            return null;
        }

        var bytes = new byte[parameter.Length];
        if (!Convert.TryFromBase64String(parameter, bytes, out var length)) return null;
        var pair = Encoding.UTF8.GetString(bytes, 0, length);
        var colon = pair.IndexOf(':');
        return colon < 0 ? null : ReaderAppKeyFormat.DigestOf(pair[(colon + 1)..]);
    }
}
