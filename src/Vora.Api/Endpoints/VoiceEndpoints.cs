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
        group.MapGet("/", (ClaimsPrincipal user, IVoiceManager voices) => Results.Ok(voices.List(user.CanUseReadAlong()))).WithName("ListVoices").Produces<VoicesVM>(StatusCodes.Status200OK);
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
