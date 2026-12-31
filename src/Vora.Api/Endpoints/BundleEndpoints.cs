using System.Text.Json;
using Vora.Application.Templates;

namespace Vora.Api.Endpoints;

/// <summary>What the client template and admin theme routes answer in the same way.</summary>
internal static class BundleEndpoints
{
    public const long MaxImportBytes = 100L * 1024 * 1024;

    public static async Task<IResult> TryAsync(string noun, Func<Task<IResult>> action)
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
            return Refuse($"The {noun}'s settings aren't valid.");
        }
    }

    public static IResult Refuse(string message) => Results.BadRequest(new { message });

    public static IResult Found<T>(T? item) where T : class => item == null ? Results.NotFound() : Results.Ok(item);

    public static async Task<IResult> AddPictureAsync(IFormFile file, Func<byte[], Task<string?>> add)
    {
        if (file.Length > TemplateFiles.MaxPictureBytes) return Refuse("The picture is larger than 10 MB.");

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        return await add(buffer.ToArray()) is { } name ? Results.Ok(new TemplatePictureVM(name)) : Results.NotFound();
    }

    public static IResult Download(string id, byte[]? zip) => zip == null ? Results.NotFound() : Results.File(zip, "application/zip", $"{id}.zip");
}
