using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Vora.Api.Extensions;
using Vora.Application.Logging;
using Vora.Application.Workers;
using Vora.Transcoding.Workers;

namespace Vora.Api.Hubs;

public sealed class WorkerJoinTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    IOptions<WorkersOptions> workers,
    WorkerJoinAttempts attempts,
    IWorkerRegistry registry) : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    public const string SchemeName = "TranscodeWorker";
    public const string PolicyName = "TranscodeWorker";

    private const string BearerPrefix = "Bearer ";
    private const string AccessTokenQuery = "access_token";
    private const string UnknownAddress = "unknown";

    private bool _blocked;
    private string? _versionRefusal;

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var address = Context.GetClientAddress() ?? UnknownAddress;
        if (attempts.IsBlocked(address))
        {
            _blocked = true;
            Logger.LogDebug("Refused a transcode worker from {Address}: too many wrong join tokens.", address);
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var presented = PresentedToken();
        if (presented is not null && Matches(presented, workers.Value.JoinToken))
        {
            var versionRefusal = WorkerCompatibility.WhyRefusedAtConnect(
                Request.Headers[WorkerProtocol.WorkerVersionHeader].ToString(),
                Request.Headers[WorkerProtocol.WorkerProtocolHeader].ToString(),
                registry.ServerVersion);
            if (versionRefusal is not null)
            {
                _versionRefusal = versionRefusal;
                Logger.LogWarning("Refused a transcode worker from {Address}: {Reason}", address, LogValue.SingleLine(versionRefusal));
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, SchemeName)], SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }

        var reason = presented is null ? "no join token" : "a wrong join token";
        if (attempts.Failed(address))
        {
            Logger.LogWarning(
                "Refused a transcode worker from {Address}: {Reason}. That address is refused for up to {Minutes} minutes after {Attempts} wrong join tokens.",
                address,
                reason,
                WorkerJoinAttempts.Window.TotalMinutes,
                WorkerJoinAttempts.PermitLimit);
        }
        else
        {
            Logger.LogWarning("Refused a transcode worker from {Address}: {Reason}.", address, reason);
        }
        return Task.FromResult(AuthenticateResult.NoResult());
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (_versionRefusal is not null)
        {
            Response.StatusCode = StatusCodes.Status409Conflict;
            Response.Headers[WorkerProtocol.ServerVersionHeader] = registry.ServerVersion;
            Response.ContentType = "text/plain; charset=utf-8";
            return Response.WriteAsync(_versionRefusal, Context.RequestAborted);
        }
        Response.StatusCode = _blocked ? StatusCodes.Status429TooManyRequests : StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    public static bool Matches(string presented, string expected)
    {
        var wanted = expected.Trim();
        if (wanted.Length == 0) return false;
        return CryptographicOperations.FixedTimeEquals(Fingerprint(presented.Trim()), Fingerprint(wanted));
    }

    private static byte[] Fingerprint(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private string? PresentedToken()
    {
        var header = Request.Headers.Authorization.ToString();
        if (header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return NullIfBlank(header[BearerPrefix.Length..]);
        }
        return NullIfBlank(Request.Query[AccessTokenQuery].ToString());
    }

    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
