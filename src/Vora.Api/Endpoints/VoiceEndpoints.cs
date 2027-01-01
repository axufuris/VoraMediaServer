using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Voices;

namespace Vora.Api.Endpoints;

public sealed record SpeakTextDto(string? Text, string? Voice, double? Speed);

public static class VoiceEndpoints
{
    public static IEndpointRouteBuilder MapVoiceEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/voices").WithTags("Voices").RequireAuthorization();
        group.MapGet("/", async (ClaimsPrincipal user, IVoiceManager voices, IVoiceChoiceManager choices) => Results.Ok(voices.List(user.CanUseReadAlong(), await choices.InUseAsync(user.GetProfileId())))).WithName("ListVoices").Produces<VoicesVM>(StatusCodes.Status200OK);
        group.MapGet("/mine", async (ClaimsPrincipal user, IVoiceChoiceManager choices) => user.GetProfileId() is { } id ? Results.Ok(await choices.GetForProfileAsync(id)) : Results.Forbid())
            .WithName("GetMyVoices").Produces<VoiceChoicesVM>(StatusCodes.Status200OK);
        group.MapPut("/mine", async ([FromBody] VoiceChoices body, ClaimsPrincipal user, IVoiceChoiceManager choices) => user.GetProfileId() is { } id ? Results.Ok(await choices.SaveForProfileAsync(id, body)) : Results.Forbid())
            .WithName("SaveMyVoices").Produces<VoiceChoicesVM>(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapGet("/defaults", async (IVoiceChoiceManager choices) => Results.Ok(await choices.GetDefaultsAsync()))
            .RequireAuthorization("AdminOnly").WithName("GetDefaultVoices").Produces<VoiceChoicesVM>(StatusCodes.Status200OK);
        group.MapPut("/defaults", async ([FromBody] VoiceChoices body, IVoiceChoiceManager choices) => Results.Ok(await choices.SaveDefaultsAsync(body)))
            .RequireAuthorization("AdminOnly").WithName("SaveDefaultVoices").Produces<VoiceChoicesVM>(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapGet("/profiles/{profileId:guid}", async (Guid profileId, IVoiceChoiceManager choices) => Results.Ok(await choices.GetForProfileAsync(profileId)))
            .RequireAuthorization("AdminOnly").WithName("GetProfileVoices").Produces<VoiceChoicesVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapPut("/profiles/{profileId:guid}", async (Guid profileId, [FromBody] VoiceChoices body, IVoiceChoiceManager choices) => Results.Ok(await choices.SaveForProfileAsync(profileId, body)))
            .RequireAuthorization("AdminOnly").WithName("SaveProfileVoices").Produces<VoiceChoicesVM>(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound);
        group.MapPost("/speech", SpeakAsync)
            .WithName("SpeakText")
            .Produces<SpokenTextVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        routes.MapGet("/api/voices/clips/{token}", PlayAsync)
            .WithTags("Voices")
            .WithName("PlaySpokenText")
            .AllowAnonymous()
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        return routes;
    }

    private static async Task<IResult> SpeakAsync([FromBody] SpeakTextDto body, ClaimsPrincipal user, IVoiceManager voices, CancellationToken ct)
    {
        if (!user.CanUseReadAlong()) return Results.Forbid();
        var answer = await voices.SpeakAsync(body.Text, body.Voice, body.Speed ?? 1, ct);
        return answer.Problem switch
        {
            null => Results.Ok(answer.Spoken),
            SpeechProblem.NotReady => Results.Problem("Vora's voices are not on this server yet.", statusCode: StatusCodes.Status409Conflict, title: "No voices"),
            SpeechProblem.Busy => Results.Problem("The server is already speaking for others. Try again in a moment.", statusCode: StatusCodes.Status503ServiceUnavailable, title: "Busy"),
            SpeechProblem.TooLong => Bad($"A text can have up to {VoiceManager.LongestText} letters."),
            SpeechProblem.BadSpeed => Bad($"The speed must be between {VoiceManager.SlowestSpeed:0.#} and {VoiceManager.FastestSpeed:0.#}."),
            SpeechProblem.UnknownVoice => Bad("There is no such voice."),
            _ => Bad("There is nothing to say in this text.")
        };
    }

    private static IResult PlayAsync(string token, HttpContext http, IVoiceManager voices)
    {
        if (voices.FindClip(token) is not { } path) return Results.NotFound();
        http.Response.Headers.CacheControl = "private, max-age=86400";
        return Results.File(path, "audio/mpeg", enableRangeProcessing: true);
    }

    private static IResult Bad(string detail) => Results.Problem(detail, statusCode: StatusCodes.Status400BadRequest, title: "This text can't be spoken");
}
