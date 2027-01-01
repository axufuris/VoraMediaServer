using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Vora.Api.Extensions;
using Vora.Api.Middleware;
using Vora.Application.Templates;
using Vora.Application.Themes;

namespace Vora.Api.Endpoints;

public static class ThemeEndpoints
{
    private static readonly FileExtensionContentTypeProvider ContentTypeProvider = new();

    public static void MapThemeEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/admin/themes").WithTags("Admin Themes");

        group.MapGet("/active", GetActiveAsync).RequireAuthorization().OpenOutsideHours().Produces<ActiveThemeVM>();
        group.MapGet("/{themeId}/manifest", GetManifest)
            .RequireAuthorization()
            .OpenOutsideHours()
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        // Read by CSS and <img>, which send no sign-in.
        group.MapGet("/{themeId}/assets/{*assetPath}", GetAsset)
            .AllowAnonymous()
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        var admin = group.MapGroup("").RequireAuthorization("AdminOnly");
        admin.MapGet("/", GetAllAsync).Produces<List<AdminThemeVM>>();
        admin.MapPut("/active", SetActiveAsync)
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        admin.MapGet("/{id}", Get).Produces<AdminThemeVM>().Produces(StatusCodes.Status404NotFound);
        admin.MapPost("/check", Check).Produces<TemplateCheckVM>();
        admin.MapPost("/", CreateAsync).Produces<AdminThemeVM>().Produces(StatusCodes.Status400BadRequest);
        admin.MapPut("/{id}", UpdateAsync)
            .Produces<AdminThemeVM>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);
        admin.MapDelete("/{id}", DeleteAsync).Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
        admin.MapPost("/{id}/copy", CopyAsync)
            .Produces<AdminThemeVM>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        admin.MapPost("/{id}/pictures", AddPictureAsync)
            .DisableAntiforgery()
            .Produces<TemplatePictureVM>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        admin.MapGet("/{id}/export", Export).Produces(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        admin.MapPost("/import", ImportAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(BundleEndpoints.MaxImportBytes))
            .Produces<AdminThemeVM>()
            .Produces(StatusCodes.Status400BadRequest);
    }

    private static async Task<IResult> GetActiveAsync(IThemeManager manager) => Results.Ok(await manager.GetActiveAsync());

    private static async Task<IResult> SetActiveAsync([FromBody] SetActiveThemeRequest request, IThemeManager manager)
    {
        if (string.IsNullOrWhiteSpace(request.ThemeId)) return BundleEndpoints.Refuse("themeId is required.");
        return await manager.SetActiveIdAsync(request.ThemeId)
            ? Results.NoContent()
            : Results.NotFound(new { message = $"Unknown themeId: {request.ThemeId}" });
    }

    private static IResult GetManifest(string themeId, IThemeRegistry registry) => registry.GetManifestJson(themeId) is { } json
        ? Results.Content(json, contentType: "application/json")
        : Results.NotFound(new { message = $"No server-side manifest for theme: {themeId}" });

    private static IResult GetAsset(HttpContext httpContext, string themeId, string assetPath, IThemeAssetService assetService)
    {
        if (assetService.ResolveAssetPath(themeId, assetPath) is not { } absolutePath) return Results.NotFound();

        httpContext.Response.Headers.CacheControl =
            TemplatePictureAddress.HasVersion(assetPath) ? WebClientFileCaching.HashedAsset : WebClientFileCaching.AppShell;
        if (!ContentTypeProvider.TryGetContentType(absolutePath, out var contentType)) contentType = "application/octet-stream";
        return Results.File(absolutePath, contentType: contentType, enableRangeProcessing: true);
    }

    private static async Task<IResult> GetAllAsync(IThemeEditor editor) => Results.Ok(await editor.GetAllAsync());

    private static IResult Get(string id, IThemeEditor editor) => BundleEndpoints.Found(editor.Get(id));

    private static Task<IResult> Check([FromBody] JsonObject manifest, IThemeEditor editor) =>
        TryAsync(() => Task.FromResult(Results.Ok(editor.Check(manifest))));

    private static Task<IResult> CreateAsync([FromBody] SaveTemplateRequest request, IThemeEditor editor) =>
        TryAsync(async () => request.Manifest == null
            ? BundleEndpoints.Refuse("A manifest is required.")
            : Results.Ok(await editor.CreateAsync(request.Manifest)));

    private static Task<IResult> UpdateAsync(string id, [FromBody] SaveTemplateRequest request, IThemeEditor editor) =>
        TryAsync(async () => request.Manifest == null
            ? BundleEndpoints.Refuse("A manifest is required.")
            : BundleEndpoints.Found(await editor.UpdateAsync(id, request.Manifest, request.Revision)));

    private static Task<IResult> DeleteAsync(string id, IThemeEditor editor) =>
        TryAsync(async () => await editor.DeleteAsync(id) ? Results.NoContent() : Results.NotFound());

    private static Task<IResult> CopyAsync(string id, [FromBody] CopyTemplateRequest request, IThemeEditor editor) =>
        TryAsync(async () => BundleEndpoints.Found(await editor.CopyAsync(id, request.Name)));

    private static Task<IResult> AddPictureAsync(string id, IFormFile file, IThemeEditor editor) =>
        TryAsync(() => BundleEndpoints.AddPictureAsync(file, upload => editor.AddPictureAsync(id, upload)));

    private static Task<IResult> Export(string id, IThemeEditor editor) =>
        TryAsync(() => Task.FromResult(BundleEndpoints.Download(id, editor.Export(id))));

    private static Task<IResult> ImportAsync(IFormFile file, IThemeEditor editor) => TryAsync(async () =>
    {
        await using var zip = file.OpenReadStream();
        return Results.Ok(await editor.ImportAsync(zip));
    });

    private static Task<IResult> TryAsync(Func<Task<IResult>> action) => BundleEndpoints.TryAsync("theme", action);

    public record SetActiveThemeRequest(string ThemeId);
}
