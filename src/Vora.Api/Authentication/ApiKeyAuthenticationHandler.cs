using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Vora.Api.Extensions;
using Vora.Application.Integrations;
using Vora.Application.Logging;
using Vora.Application.Settings;

namespace Vora.Api.Authentication;

public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    ApiKeyAttempts attempts,
    IOptions<ForwardedHeadersConfigOptions> forwarding,
    IApiKeyManager keys) : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    public const string SchemeName = "ApiKey";
    public const string HeaderName = "X-Api-Key";

    private const string UnknownAddress = "unknown";

    private string? _refusal;
    private bool _blocked;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var presented = Request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(presented)) return AuthenticateResult.NoResult();

        var address = Context.GetTrustedClientAddress(forwarding.Value);
        var attemptKey = address ?? UnknownAddress;

        var check = await keys.AuthenticateAsync(presented, address);
        if (check.IsAccepted)
        {
            var identity = new ClaimsIdentity(check.Claims, SchemeName);
            return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
        }

        if (check.Refusal == ApiKeyRefusal.Unknown && attempts.IsBlocked(attemptKey))
        {
            _blocked = true;
            return AuthenticateResult.NoResult();
        }

        _refusal = check.Refusal switch
        {
            ApiKeyRefusal.Paused => "This API key is paused. Turn it back on in Admin → External Connections → API Keys.",
            ApiKeyRefusal.Expired => "This API key has expired.",
            ApiKeyRefusal.AddressNotAllowed => "This API key can't be used from this address.",
            ApiKeyRefusal.ProfileUnavailable => "The profile this API key acts as is gone or its account is turned off.",
            _ => "That isn't an API key this server knows."
        };

        if (check.Refusal == ApiKeyRefusal.Unknown && attempts.Failed(attemptKey))
        {
            Logger.LogWarning("Refused API keys from {Address} for up to {Minutes} minutes after {Attempts} unknown keys.", attemptKey, ApiKeyAttempts.Window.TotalMinutes, ApiKeyAttempts.PermitLimit);
        }
        else if (check.Refusal != ApiKeyRefusal.Unknown)
        {
            Logger.LogInformation("Refused API key {Name} from {Address}: {Reason}", LogValue.SingleLine(check.KeyName), attemptKey, _refusal);
        }
        return AuthenticateResult.NoResult();
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = _blocked ? StatusCodes.Status429TooManyRequests : StatusCodes.Status401Unauthorized;
        return Response.WriteAsJsonAsync(new { error = _blocked ? "Too many unknown API keys from this address. Try again later." : _refusal ?? $"Send an API key in the {HeaderName} header." });
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Response.WriteAsJsonAsync(new { error = "This API key isn't allowed to do that. Give it the scope in Admin → External Connections → API Keys." });
    }
}
