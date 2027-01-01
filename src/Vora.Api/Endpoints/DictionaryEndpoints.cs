using Microsoft.AspNetCore.Mvc;
using Vora.Application.Dictionary;

namespace Vora.Api.Endpoints;

public static class DictionaryEndpoints
{
    public static IEndpointRouteBuilder MapDictionaryEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/dictionary", LookUpAsync)
            .WithTags("Books")
            .WithName("LookUpWord")
            .RequireAuthorization()
            .Produces<DictionaryEntryVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return routes;
    }

    private static async Task<IResult> LookUpAsync([FromQuery] string? word, [FromQuery] string? language, IDictionaryManager dictionary, CancellationToken ct)
    {
        var result = await dictionary.LookUpAsync(word, language, ct);
        return result.Outcome switch
        {
            DictionaryOutcome.Found => Results.Ok(result.Entry),
            DictionaryOutcome.NotFound => Results.NotFound(),
            DictionaryOutcome.NotAWord => Results.Problem($"Select a word or up to {DictionaryWords.MostWords} words.", statusCode: StatusCodes.Status400BadRequest),
            _ => Results.Problem("The dictionary can't be reached right now.", statusCode: StatusCodes.Status503ServiceUnavailable),
        };
    }
}
