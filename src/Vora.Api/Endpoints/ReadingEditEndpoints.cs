using Microsoft.AspNetCore.Mvc;
using Vora.Application.Books.Editing;

namespace Vora.Api.Endpoints;

public class SetNameDto
{
    public string? Name { get; set; }
}

public class MergeIntoDto
{
    public Guid MergedId { get; set; }
}

public static class ReadingEditEndpoints
{
    public static IEndpointRouteBuilder MapReadingEditEndpoints(this IEndpointRouteBuilder routes)
    {
        var books = routes.MapGroup("/api/books").WithTags("Books").RequireAuthorization("AdminOnly");
        var comics = routes.MapGroup("/api/comics").WithTags("Comics").RequireAuthorization("AdminOnly");

        MapRead<BookEdits>(books.MapGet("/{id:guid}/edits", async (Guid id, IReadingEditManager edits, CancellationToken ct) => Found(await edits.GetBookAsync(id, ct))), "GetBookEdits");
        MapSave(books.MapPut("/{id:guid}/edits", (Guid id, [FromBody] BookEdits body, IReadingEditManager edits, CancellationToken ct) => SaveAsync(body.Title, () => edits.SaveBookAsync(id, body, ct))), "SaveBookEdits");
        MapRead<ComicSeriesEdits>(comics.MapGet("/series/{id:guid}/edits", async (Guid id, IReadingEditManager edits, CancellationToken ct) => Found(await edits.GetComicSeriesAsync(id, ct))), "GetComicSeriesEdits");
        MapSave(comics.MapPut("/series/{id:guid}/edits", (Guid id, [FromBody] ComicSeriesEdits body, IReadingEditManager edits, CancellationToken ct) => SaveAsync(body.Title, () => edits.SaveComicSeriesAsync(id, body, ct))), "SaveComicSeriesEdits");
        MapRead<ComicIssueEdits>(comics.MapGet("/issues/{id:guid}/edits", async (Guid id, IReadingEditManager edits, CancellationToken ct) => Found(await edits.GetComicIssueAsync(id, ct))), "GetComicIssueEdits");
        MapSave(comics.MapPut("/issues/{id:guid}/edits", (Guid id, [FromBody] ComicIssueEdits body, IReadingEditManager edits, CancellationToken ct) => SaveAsync(body.Title, () => edits.SaveComicIssueAsync(id, body, ct))), "SaveComicIssueEdits");

        MapNames(books, "/series", NamedKind.BookSeries, "BookSeries");
        MapNames(books, "/people", NamedKind.Person, "BookPerson");
        MapNames(comics, "/series", NamedKind.ComicSeries, "ComicSeries");

        MapChange(books.MapPut("/series/{id:guid}/name", (Guid id, [FromBody] SetNameDto body, IReadingEditManager edits, CancellationToken ct) => RenameAsync(NamedKind.BookSeries, id, body, edits, ct)), "RenameBookSeries");
        MapChange(books.MapPut("/people/{id:guid}/name", (Guid id, [FromBody] SetNameDto body, IReadingEditManager edits, CancellationToken ct) => RenameAsync(NamedKind.Person, id, body, edits, ct)), "RenameBookPerson");
        MapChange(books.MapPost("/people/{id:guid}/names", async (Guid id, [FromBody] SetNameDto body, IReadingEditManager edits, CancellationToken ct) => Describe(await edits.AddNameAsync(id, body.Name, ct))), "AddBookPersonName");
        return routes;
    }

    private static void MapNames(RouteGroupBuilder group, string path, NamedKind kind, string name)
    {
        MapRead<KnownNamesVM>(group.MapGet($"{path}/{{id:guid}}/names", async (Guid id, IReadingEditManager edits, CancellationToken ct) => Found(await edits.GetNamesAsync(kind, id, ct))), $"Get{name}Names");
        MapChange(group.MapPost($"{path}/{{id:guid}}/merge", async (Guid id, [FromBody] MergeIntoDto body, IReadingEditManager edits, CancellationToken ct) => Describe(await edits.MergeAsync(kind, id, body.MergedId, ct))), $"Merge{name}");
        group.MapDelete($"{path}/{{id:guid}}/names/{{nameId:guid}}", async (Guid id, Guid nameId, IReadingEditManager edits, CancellationToken ct) => await edits.ForgetNameAsync(kind, id, nameId, ct) ? Results.NoContent() : Results.NotFound())
            .WithName($"Forget{name}Name")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);
    }

    private static void MapRead<T>(RouteHandlerBuilder route, string name) =>
        route.WithName(name).Produces<T>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);

    private static void MapSave(RouteHandlerBuilder route, string name) =>
        route.WithName(name).Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status400BadRequest);

    private static void MapChange(RouteHandlerBuilder route, string name)
    {
        MapSave(route, name);
        route.ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static IResult Found<T>(T? value) => value is null ? Results.NotFound() : Results.Ok(value);

    private static async Task<IResult> SaveAsync(string? title, Func<Task<bool>> save)
    {
        if (string.IsNullOrWhiteSpace(title)) return Results.Problem("Give it a title.", statusCode: StatusCodes.Status400BadRequest, title: "No title");
        return await save() ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> RenameAsync(NamedKind kind, Guid id, SetNameDto body, IReadingEditManager edits, CancellationToken ct) =>
        Describe(await edits.RenameAsync(kind, id, body.Name, ct));

    private static IResult Describe(NameChange change) => change switch
    {
        NameChange.Done => Results.NoContent(),
        NameChange.NotFound => Results.NotFound(),
        NameChange.InUse => Results.Problem("Someone else in your libraries has this name. Merge the two instead.", statusCode: StatusCodes.Status409Conflict, title: "Name already used"),
        _ => Results.Problem("That can't be done with this name or title.", statusCode: StatusCodes.Status400BadRequest, title: "Not possible")
    };
}
