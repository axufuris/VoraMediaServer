using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Vora.Application.Templates;

namespace Vora.Api.Endpoints;

public static class AdminTemplateEndpoints
{
    public static void MapAdminTemplateEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/admin/templates").WithTags("Admin Templates").RequireAuthorization("AdminOnly");

        group.MapGet("/", GetAllAsync).Produces<List<AdminTemplateVM>>();
        group.MapGet("/{id}", Get).Produces<AdminTemplateVM>().Produces(StatusCodes.Status404NotFound);
        group.MapPost("/check", Check).Produces<TemplateCheckVM>();
        group.MapPost("/", CreateAsync).Produces<AdminTemplateVM>().Produces(StatusCodes.Status400BadRequest);
        group.MapPut("/{id}", UpdateAsync)
            .Produces<AdminTemplateVM>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);
        group.MapDelete("/{id}", DeleteAsync).Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
        group.MapPost("/{id}/copy", CopyAsync)
            .Produces<AdminTemplateVM>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        group.MapPut("/{id}/sharing", SetSharingAsync).Produces<AdminTemplateVM>().Produces(StatusCodes.Status404NotFound);
        group.MapPost("/{id}/pictures", AddPictureAsync)
            .DisableAntiforgery()
            .Produces<TemplatePictureVM>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        group.MapGet("/{id}/export", Export).Produces(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapPost("/import", ImportAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(BundleEndpoints.MaxImportBytes))
            .Produces<AdminTemplateVM>()
            .Produces(StatusCodes.Status400BadRequest);
        group.MapGet("/holidays", GetHolidays).Produces<List<HolidayTemplateVM>>();
        group.MapPost("/holidays/{id}", AddHolidayAsync)
            .Produces<AdminTemplateVM>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> GetAllAsync(IClientTemplateEditor editor) => Results.Ok(await editor.GetAllAsync());

    private static IResult Get(string id, IClientTemplateEditor editor) => BundleEndpoints.Found(editor.Get(id));

    private static Task<IResult> Check([FromBody] JsonObject manifest, IClientTemplateEditor editor) =>
        TryAsync(() => Task.FromResult(Results.Ok(editor.Check(manifest))));

    private static Task<IResult> CreateAsync([FromBody] SaveTemplateRequest request, IClientTemplateEditor editor) =>
        TryAsync(async () => request.Manifest == null ? BundleEndpoints.Refuse("A manifest is required.") : Results.Ok(await editor.CreateAsync(request.Manifest)));

    private static Task<IResult> UpdateAsync(string id, [FromBody] SaveTemplateRequest request, IClientTemplateEditor editor) =>
        TryAsync(async () => request.Manifest == null ? BundleEndpoints.Refuse("A manifest is required.") : BundleEndpoints.Found(await editor.UpdateAsync(id, request.Manifest, request.Revision)));

    private static Task<IResult> DeleteAsync(string id, IClientTemplateEditor editor) =>
        TryAsync(async () => await editor.DeleteAsync(id) ? Results.NoContent() : Results.NotFound());

    private static Task<IResult> CopyAsync(string id, [FromBody] CopyTemplateRequest request, IClientTemplateEditor editor) =>
        TryAsync(async () => BundleEndpoints.Found(await editor.CopyAsync(id, request.Name)));

    private static Task<IResult> SetSharingAsync(string id, [FromBody] TemplateSharing sharing, IClientTemplateEditor editor) =>
        TryAsync(async () => BundleEndpoints.Found(await editor.SetSharingAsync(id, sharing)));

    private static Task<IResult> AddPictureAsync(string id, IFormFile file, IClientTemplateEditor editor) =>
        TryAsync(() => BundleEndpoints.AddPictureAsync(file, upload => editor.AddPictureAsync(id, upload)));

    private static Task<IResult> Export(string id, IClientTemplateEditor editor) =>
        TryAsync(() => Task.FromResult(BundleEndpoints.Download(id, editor.Export(id))));

    private static Task<IResult> ImportAsync(IFormFile file, IClientTemplateEditor editor) => TryAsync(async () =>
    {
        await using var zip = file.OpenReadStream();
        return Results.Ok(await editor.ImportAsync(zip));
    });

    private static IResult GetHolidays(IClientTemplateEditor editor) => Results.Ok(editor.GetHolidays());

    private static Task<IResult> AddHolidayAsync(string id, IClientTemplateEditor editor) =>
        TryAsync(async () => BundleEndpoints.Found(await editor.AddHolidayAsync(id)));

    private static Task<IResult> TryAsync(Func<Task<IResult>> action) => BundleEndpoints.TryAsync("template", action);
}
