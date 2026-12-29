using Microsoft.AspNetCore.Mvc;
using Vora.Application.Integrations;

namespace Vora.Api.Endpoints;

public static class IntegrationEndpoints
{
    private const int DefaultDeliveryLimit = 50;

    public static IEndpointRouteBuilder MapIntegrationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integrations").WithTags("Integrations (Admin)").RequireAuthorization("AdminOnly");

        var keys = group.MapGroup("/api-keys");
        keys.MapGet("/", GetKeysAsync).WithName("ListApiKeys").Produces<List<ApiKeyVM>>();
        keys.MapGet("/scopes", GetScopes).WithName("ListApiKeyScopes").Produces<IReadOnlyList<ApiScopeVM>>();
        keys.MapPost("/", CreateKeyAsync).WithName("CreateApiKey")
            .Produces<CreatedApiKeyVM>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest);
        keys.MapPut("/{id:guid}", UpdateKeyAsync).WithName("UpdateApiKey")
            .Produces<ApiKeyVM>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        keys.MapPost("/{id:guid}/replace", ReplaceKeyAsync).WithName("ReplaceApiKeySecret")
            .Produces<CreatedApiKeyVM>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        keys.MapDelete("/{id:guid}", DeleteKeyAsync).WithName("DeleteApiKey")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);

        var webhooks = group.MapGroup("/webhooks");
        webhooks.MapGet("/", GetWebhooksAsync).WithName("ListOutgoingWebhooks").Produces<List<OutgoingWebhookVM>>();
        webhooks.MapGet("/events", GetEvents).WithName("ListOutgoingWebhookEvents").Produces<IReadOnlyList<OutgoingWebhookEventVM>>();
        webhooks.MapGet("/deliveries", GetDeliveries).WithName("ListOutgoingWebhookDeliveries").Produces<IReadOnlyList<OutgoingWebhookDeliveryVM>>();
        webhooks.MapPost("/", CreateWebhookAsync).WithName("CreateOutgoingWebhook")
            .Produces<CreatedOutgoingWebhookVM>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest);
        webhooks.MapPut("/{id:guid}", UpdateWebhookAsync).WithName("UpdateOutgoingWebhook")
            .Produces<OutgoingWebhookVM>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        webhooks.MapPost("/{id:guid}/secret", RegenerateSecretAsync).WithName("RegenerateOutgoingWebhookSecret")
            .Produces<OutgoingWebhookSecretVM>()
            .Produces(StatusCodes.Status404NotFound);
        webhooks.MapPost("/{id:guid}/test", SendTestAsync).WithName("TestOutgoingWebhook")
            .Produces<OutgoingWebhookDeliveryVM>()
            .Produces(StatusCodes.Status404NotFound);
        webhooks.MapDelete("/{id:guid}", DeleteWebhookAsync).WithName("DeleteOutgoingWebhook")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);

        return routes;
    }

    private static IResult Answer<T>(IntegrationResult<T> result) where T : class =>
        result.NotFound ? Results.NotFound()
        : result.Value is { } value ? Results.Ok(value)
        : Results.BadRequest(new { error = result.Error });

    private static async Task<IResult> GetKeysAsync(IApiKeyManager manager) => Results.Ok(await manager.GetKeysAsync());

    private static IResult GetScopes() => Results.Ok(ApiScopes.All);

    private static async Task<IResult> CreateKeyAsync([FromBody] SaveApiKeyRequest request, IApiKeyManager manager)
    {
        var result = await manager.CreateAsync(request);
        return result.Value is { } created
            ? Results.Created($"/api/integrations/api-keys/{created.Key.Id}", created)
            : Results.BadRequest(new { error = result.Error });
    }

    private static async Task<IResult> UpdateKeyAsync(Guid id, [FromBody] SaveApiKeyRequest request, IApiKeyManager manager) =>
        Answer(await manager.UpdateAsync(id, request));

    private static async Task<IResult> ReplaceKeyAsync(Guid id, OptionalJsonBody<ReplaceApiKeyRequest> body, IApiKeyManager manager) =>
        Answer(await manager.ReplaceSecretAsync(id, body.Value));

    private static async Task<IResult> DeleteKeyAsync(Guid id, IApiKeyManager manager) =>
        await manager.DeleteAsync(id) ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> GetWebhooksAsync(IOutgoingWebhookManager manager) => Results.Ok(await manager.GetWebhooksAsync());

    private static IResult GetEvents() => Results.Ok(OutgoingWebhookEvents.All);

    private static IResult GetDeliveries([FromQuery] Guid? webhookId, [FromQuery] int? limit, IOutgoingWebhookManager manager) =>
        Results.Ok(manager.GetDeliveries(limit ?? DefaultDeliveryLimit, webhookId));

    private static async Task<IResult> CreateWebhookAsync([FromBody] SaveOutgoingWebhookRequest request, IOutgoingWebhookManager manager)
    {
        var result = await manager.CreateAsync(request);
        return result.Value is { } created
            ? Results.Created($"/api/integrations/webhooks/{created.Webhook.Id}", created)
            : Results.BadRequest(new { error = result.Error });
    }

    private static async Task<IResult> UpdateWebhookAsync(Guid id, [FromBody] SaveOutgoingWebhookRequest request, IOutgoingWebhookManager manager) =>
        Answer(await manager.UpdateAsync(id, request));

    private static async Task<IResult> RegenerateSecretAsync(Guid id, IOutgoingWebhookManager manager) =>
        await manager.RegenerateSecretAsync(id) is { } secret ? Results.Ok(secret) : Results.NotFound();

    private static async Task<IResult> SendTestAsync(Guid id, IOutgoingWebhookManager manager, CancellationToken cancellationToken) =>
        await manager.SendTestAsync(id, cancellationToken) is { } delivery ? Results.Ok(delivery) : Results.NotFound();

    private static async Task<IResult> DeleteWebhookAsync(Guid id, IOutgoingWebhookManager manager) =>
        await manager.DeleteAsync(id) ? Results.NoContent() : Results.NotFound();
}
