using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Vora.Application.Templates;

namespace Vora.Api.Endpoints;

public static class AdminTemplateEndpoints
{
    private const long MaxImportBytes = 100L * 1024 * 1024;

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
            .WithMetadata(new RequestSizeLimitAttribute(MaxImportBytes))
            .Produces<AdminTemplateVM>()
            .Produces(StatusCodes.Status400BadRequest);
        group.MapGet("/holidays", GetHolidays).Produces<List<HolidayTemplateVM>>();
        group.MapPost("/holidays/{id}", AddHolidayAsync)
            .Produces<AdminTemplateVM>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> GetAllAsync(IClientTemplateEditor editor) => Results.Ok(await editor.GetAllAsync());

    private static IResult Get(string id, IClientTemplateEditor editor) => Found(editor.Get(id));

    private static Task<IResult> Check([FromBody] JsonObject manifest, IClientTemplateEditor editor) =>
        TryAsync(() => Task.FromResult(Results.Ok(editor.Check(manifest))));

    private static Task<IResult> CreateAsync([FromBody] SaveTemplateRequest request, IClientTemplateEditor editor) =>
        TryAsync(async () => request.Manifest == null ? Refuse("A manifest is required.") : Results.Ok(await editor.CreateAsync(request.Manifest)));

    private static Task<IResult> UpdateAsync(string id, [FromBody] SaveTemplateRequest request, IClientTemplateEditor editor) =>
        TryAsync(async () => request.Manifest == null ? Refuse("A manifest is required.") : Found(await editor.UpdateAsync(id, request.Manifest, request.Revision)));

    private static Task<IResult> DeleteAsync(string id, IClientTemplateEditor editor) =>
        TryAsync(async () => await editor.DeleteAsync(id) ? Results.NoContent() : Results.NotFound());

    private static Task<IResult> CopyAsync(string id, [FromBody] CopyTemplateRequest request, IClientTemplateEditor editor) =>
        TryAsync(async () => Found(await editor.CopyAsync(id, request.Name)));

    private static Task<IResult> SetSharingAsync(string id, [FromBody] TemplateSharing sharing, IClientTemplateEditor editor) =>
        TryAsync(async () => Found(await editor.SetSharingAsync(id, sharing)));

    private static Task<IResult> AddPictureAsync(string id, IFormFile file, IClientTemplateEditor editor) => TryAsync(async () =>
    {
        if (file.Length > TemplateFiles.MaxPictureBytes) return Refuse("The picture is larger than 10 MB.");

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        return await editor.AddPictureAsync(id, buffer.ToArray()) is { } name ? Results.Ok(new TemplatePictureVM(name)) : Results.NotFound();
    });

    private static Task<IResult> Export(string id, IClientTemplateEditor editor) => TryAsync(() => Task.FromResult(
        editor.Export(id) is { } zip ? Results.File(zip, "application/zip", $"{id}.zip") : Results.NotFound()));

    private static Task<IResult> ImportAsync(IFormFile file, IClientTemplateEditor editor) => TryAsync(async () =>
    {
        await using var zip = file.OpenReadStream();
        return Results.Ok(await editor.ImportAsync(zip));
    });

    private static IResult GetHolidays(IClientTemplateEditor editor) => Results.Ok(editor.GetHolidays());

    private static Task<IResult> AddHolidayAsync(string id, IClientTemplateEditor editor) =>
        TryAsync(async () => Found(await editor.AddHolidayAsync(id)));

    private static IResult Found(AdminTemplateVM? template) => template == null ? Results.NotFound() : Results.Ok(template);

    private static async Task<IResult> TryAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (TemplateChangedException ex)
        {
            return Results.Conflict(new { message = ex.Message });
        }
        catch (TemplateEditException ex)
        {
            return Refuse(ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException)
        {
            return Refuse("The template's settings aren't valid.");
        }
    }

    private static IResult Refuse(string message) => Results.BadRequest(new { message });
}
