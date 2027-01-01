using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Books.Translation;

namespace Vora.Api.Endpoints;

public class TranslateWordsDto
{
    public string? Text { get; set; }
    public string? To { get; set; }
}

public class TranslatedWordsVM
{
    public string Text { get; set; } = string.Empty;
}

public static class BookTranslationEndpoints
{
    public static IEndpointRouteBuilder MapBookTranslationEndpoints(this IEndpointRouteBuilder routes)
    {
        var books = routes.MapGroup("/api/books").WithTags("Books").RequireAuthorization();
        books.MapGet("/translation", async (IBookTranslator translator, CancellationToken ct) => Results.Ok(await translator.GetOptionsAsync(ct)))
            .WithName("GetBookTranslation")
            .Produces<TranslationOptionsVM>(StatusCodes.Status200OK);
        books.MapPost("/{bookId:guid}/translation", TranslateAsync)
            .WithName("TranslateBookWords")
            .Produces<TranslatedWordsVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return routes;
    }

    private static async Task<IResult> TranslateAsync(Guid bookId, [FromBody] TranslateWordsDto body, ClaimsPrincipal user, IBookTranslator translator, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        var result = await translator.TranslateAsync(profileId, bookId, body.Text, body.To, user.GetMediaAccessFilter(), ct);
        return result.Outcome switch
        {
            TranslationOutcome.Translated => Results.Ok(new TranslatedWordsVM { Text = result.Text }),
            TranslationOutcome.NotFound => Results.NotFound(),
            TranslationOutcome.NotAllowed => Results.Problem(result.Text, statusCode: StatusCodes.Status400BadRequest),
            _ => Results.Problem(result.Text, statusCode: StatusCodes.Status503ServiceUnavailable),
        };
    }
}
