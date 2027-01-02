using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Artwork;
using Vora.Application.FileSystem;
using Vora.Application.VideoPeople;
using Vora.Application.VideoPeople.Requests;
using Vora.Application.VideoPeople.ViewModels;

namespace Vora.Api.Endpoints;

public static class VideoPeopleEndpoints
{
    private const string NameTaken = "Somebody already has that name. Pick them from the list, or add a surname.";

    public static RouteGroupBuilder MapVideoPeopleEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/people").WithTags("VideoPeople").RequireAuthorization();

        group.MapGet("/", ListAsync)
            .WithName("ListVideoPeople")
            .Produces<List<VideoPersonVM>>();
        group.MapGet("/{id:guid}", GetAsync)
            .WithName("GetVideoPerson")
            .Produces<VideoPersonDetailsVM>()
            .Produces(StatusCodes.Status404NotFound);

        var admin = group.MapGroup("").RequireAuthorization("AdminOnly");
        admin.MapPost("/", CreateAsync)
            .WithName("CreateVideoPerson")
            .Produces<VideoPersonVM>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        admin.MapPut("/{id:guid}", UpdateAsync)
            .WithName("UpdateVideoPerson")
            .Produces<VideoPersonVM>()
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        admin.MapDelete("/{id:guid}", DeleteAsync)
            .WithName("DeleteVideoPerson")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);
        admin.MapPost("/{id:guid}/merge", MergeAsync)
            .WithName("MergeVideoPeople")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status400BadRequest);
        admin.MapPut("/tags", TagAsync)
            .WithName("TagVideoPeople")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        admin.MapPost("/{id:guid}/photo", UploadPhotoAsync)
            .WithName("UploadVideoPersonPhoto")
            .DisableAntiforgery()
            .Produces<UploadedImageResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status400BadRequest);
        admin.MapPost("/{id:guid}/photo/frame", UseFrameAsync)
            .WithName("UseVideoFrameAsPersonPhoto")
            .Produces<UploadedImageResponse>()
            .Produces(StatusCodes.Status404NotFound);
        admin.MapDelete("/{id:guid}/photo", RemovePhotoAsync)
            .WithName("RemoveVideoPersonPhoto")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);
        admin.MapGet("/frames/{mediaItemId:guid}", PreviewFrameAsync)
            .WithName("PreviewVideoFrame")
            .Produces<byte[]>(StatusCodes.Status200OK, "image/jpeg")
            .Produces(StatusCodes.Status404NotFound);

        return group;
    }

    private static async Task<IResult> ListAsync([FromQuery] Guid? libraryId, ClaimsPrincipal user, IVideoPeopleManager manager, CancellationToken cancellationToken) =>
        Results.Ok(await manager.ListAsync(user.GetMediaAccessFilter(), libraryId, user.IsAdmin(), cancellationToken));

    private static async Task<IResult> GetAsync(Guid id, ClaimsPrincipal user, IVideoPeopleManager manager, CancellationToken cancellationToken) =>
        await manager.GetAsync(id, user.GetProfileId(), user.GetMediaAccessFilter(), user.IsAdmin(), cancellationToken) is { } person
            ? Results.Ok(person)
            : Results.NotFound();

    private static async Task<IResult> CreateAsync([FromBody] CreateVideoPersonRequest request, IVideoPeopleManager manager, CancellationToken cancellationToken)
    {
        var result = await manager.CreateAsync(request, cancellationToken);
        return result.Outcome == VideoPersonOutcome.Saved
            ? Results.Created($"/api/people/{result.Person?.Id}", result.Person)
            : Refused();
    }

    private static async Task<IResult> UpdateAsync(Guid id, [FromBody] UpdateVideoPersonRequest request, IVideoPeopleManager manager, CancellationToken cancellationToken)
    {
        var result = await manager.UpdateAsync(id, request, cancellationToken);
        return result.Outcome switch
        {
            VideoPersonOutcome.Saved => Results.Ok(result.Person),
            VideoPersonOutcome.NotFound => Results.NotFound(),
            _ => Refused()
        };
    }

    private static async Task<IResult> DeleteAsync(Guid id, IVideoPeopleManager manager, CancellationToken cancellationToken) =>
        Done(await manager.DeleteAsync(id, cancellationToken));

    private static async Task<IResult> MergeAsync(Guid id, [FromBody] MergeVideoPersonRequest request, IVideoPeopleManager manager, CancellationToken cancellationToken) =>
        Done(await manager.MergeAsync(id, request.DuplicateId, cancellationToken));

    private static async Task<IResult> TagAsync([FromBody] TagVideoPeopleRequest request, IVideoPeopleManager manager, CancellationToken cancellationToken) =>
        Done(await manager.TagAsync(request, cancellationToken));

    private static async Task<IResult> UploadPhotoAsync(
        Guid id,
        IFormFile file,
        [FromQuery] double? x,
        [FromQuery] double? y,
        [FromQuery] double? width,
        [FromQuery] double? height,
        IVideoPeopleManager manager,
        CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        var crop = x is { } left && y is { } top && width is { } across && height is { } down ? new PictureCrop(left, top, across, down) : null;
        return Photo(await manager.UploadPhotoAsync(id, new UploadedFile(stream, file.FileName, file.ContentType), crop, cancellationToken));
    }

    private static async Task<IResult> UseFrameAsync(Guid id, [FromBody] VideoPersonFrameRequest request, IVideoPeopleManager manager, CancellationToken cancellationToken) =>
        Photo(await manager.UseFrameAsync(id, request, cancellationToken));

    private static async Task<IResult> RemovePhotoAsync(Guid id, IVideoPeopleManager manager, CancellationToken cancellationToken) =>
        Done(await manager.RemovePhotoAsync(id, cancellationToken));

    private static async Task<IResult> PreviewFrameAsync(Guid mediaItemId, [FromQuery] double? seconds, IVideoPeopleManager manager, CancellationToken cancellationToken) =>
        await manager.PreviewFrameAsync(mediaItemId, seconds ?? 0, cancellationToken) is { } frame
            ? Results.Bytes(frame, "image/jpeg")
            : Results.NotFound();

    private static IResult Done(bool found) => found ? Results.NoContent() : Results.NotFound();

    private static IResult Photo(string? url) => url == null ? Results.NotFound() : Results.Ok(new UploadedImageResponse { Url = url });

    private static IResult Refused() => Results.Problem(NameTaken, statusCode: StatusCodes.Status409Conflict, title: "Name already used");
}
