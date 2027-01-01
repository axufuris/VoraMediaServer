using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.Catalog;

internal enum CatalogVerdict
{
    Answered,
    NotFound,
    Refused,
    RateLimited,
    Failed
}

internal sealed record CatalogJson(JsonElement Root);

internal sealed record CatalogRequest(string Address, string Resource)
{
    public string? Credential { get; init; }
    public Action<HttpRequestMessage>? Prepare { get; init; }
    public string? Contact { get; init; }
}

internal sealed class CatalogClient(
    string pluginId,
    string serviceName,
    string httpClientName,
    IHttpClientFactory httpClientFactory,
    IServiceScopeFactory scopeFactory,
    ILogger logger,
    CatalogGate gate,
    Func<HttpStatusCode, JsonElement?, CatalogVerdict>? judge = null)
{
    private const string SwitchSetting = "is_enabled";
    private const string SwitchedOff = "false";

    private readonly Func<HttpStatusCode, JsonElement?, CatalogVerdict> _judge = judge ?? JudgeByStatus;

    public async Task<CatalogAnswer<CatalogJson>> GetAsync(CatalogRequest request, CancellationToken cancellationToken)
    {
        if (await SettingAsync(SwitchSetting) == SwitchedOff) return CatalogAnswer<CatalogJson>.Unavailable(CatalogProblem.SwitchedOff);

        var retried = false;
        while (true)
        {
            if (await gate.WaitTurnAsync(request.Resource, request.Credential, cancellationToken) is { } blocked)
            {
                return CatalogAnswer<CatalogJson>.Unavailable(blocked.Problem, blocked.UntilUtc);
            }

            try
            {
                using var response = await SendAsync(request, cancellationToken);
                var body = await ReadBodyAsync(response, cancellationToken);
                gate.ReadLimits(response.Headers);

                switch (_judge(response.StatusCode, body))
                {
                    case CatalogVerdict.Answered when body is { } root:
                        gate.Answered();
                        return CatalogAnswer<CatalogJson>.Found(new CatalogJson(root));
                    case CatalogVerdict.NotFound:
                        gate.Answered();
                        return CatalogAnswer<CatalogJson>.NotFound();
                    case CatalogVerdict.Refused:
                        gate.Refuse(request.Credential);
                        logger.LogWarning("{Service} refused this server's credentials ({Status}); no lookups until they are changed on the Plugins page.", serviceName, (int)response.StatusCode);
                        return CatalogAnswer<CatalogJson>.Unavailable(CatalogProblem.CredentialsRefused);
                    case CatalogVerdict.RateLimited:
                        var pause = gate.Pause(gate.RetryAfter(response.Headers), CatalogProblem.RateLimited);
                        logger.LogWarning("{Service} is rate-limiting this server; no lookups until {Until} UTC.", serviceName, pause.UntilUtc);
                        if (retried) return CatalogAnswer<CatalogJson>.Unavailable(pause.Problem, pause.UntilUtc);
                        retried = true;
                        continue;
                    default:
                        return Failed($"HTTP {(int)response.StatusCode}", null);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return Failed(ex.GetType().Name, ex);
            }
        }
    }

    public async Task<PluginConnectionTestResult> TestAsync(CatalogRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendAsync(request, cancellationToken);
            var body = await ReadBodyAsync(response, cancellationToken);
            switch (_judge(response.StatusCode, body))
            {
                case CatalogVerdict.Answered when body != null:
                    gate.Recovered();
                    return PluginConnectionTestResult.Ok(request.Credential == null
                        ? $"{serviceName} answered."
                        : $"{serviceName} answered and accepted your credentials.");
                case CatalogVerdict.Refused:
                    return PluginConnectionTestResult.Fail($"{serviceName} refused these credentials.");
                case CatalogVerdict.RateLimited:
                    return PluginConnectionTestResult.Fail($"{serviceName} is rate-limiting this server right now. Try again later.");
                default:
                    return PluginConnectionTestResult.Fail($"{serviceName} gave an answer Vora can't read (HTTP {(int)response.StatusCode}).");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return PluginConnectionTestResult.Fail($"Could not reach {serviceName}: {ex.Message}");
        }
    }

    public async Task<bool> IsSwitchedOnAsync() => await SettingAsync(SwitchSetting) != SwitchedOff;

    public async Task<string?> SettingAsync(string key)
    {
        using var scope = scopeFactory.CreateScope();
        var value = await scope.ServiceProvider.GetRequiredService<IPluginSettingsProvider>().GetSettingAsync(pluginId, key);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public static CatalogVerdict JudgeByStatus(HttpStatusCode status, JsonElement? body) => (int)status switch
    {
        >= 200 and < 300 => body == null ? CatalogVerdict.Failed : CatalogVerdict.Answered,
        400 or 404 or 410 or 422 => CatalogVerdict.NotFound,
        401 => CatalogVerdict.Refused,
        420 or 429 => CatalogVerdict.RateLimited,
        _ => CatalogVerdict.Failed,
    };

    private async Task<HttpResponseMessage> SendAsync(CatalogRequest request, CancellationToken cancellationToken)
    {
        using var client = httpClientFactory.CreateClient(httpClientName);
        using var message = new HttpRequestMessage(HttpMethod.Get, request.Address);
        request.Prepare?.Invoke(message);
        if (request.Contact is { } contact) message.Headers.TryAddWithoutValidation("User-Agent", $"{client.DefaultRequestHeaders.UserAgent} ({contact})".Trim());
        return await client.SendAsync(message, cancellationToken);
    }

    private static async Task<JsonElement?> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private CatalogAnswer<CatalogJson> Failed(string reason, Exception? ex)
    {
        if (gate.Failed() is { } pause)
        {
            logger.LogWarning(ex, "{Service} failed {Count} lookups in a row (last: {Reason}); no lookups until {Until} UTC.", serviceName, CatalogGate.FailuresBeforePause, reason, pause.UntilUtc);
            return CatalogAnswer<CatalogJson>.Unavailable(pause.Problem, pause.UntilUtc);
        }
        logger.LogInformation("{Service} lookup failed: {Reason}.", serviceName, reason);
        return CatalogAnswer<CatalogJson>.Unavailable(CatalogProblem.Unreachable);
    }
}
