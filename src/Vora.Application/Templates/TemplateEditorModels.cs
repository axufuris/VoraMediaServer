using System.Text.Json.Nodes;

namespace Vora.Application.Templates;

/// <summary>Something the admin can put right. The message is shown as it is.</summary>
public class TemplateEditException(string message) : Exception(message);

public sealed class TemplateChangedException(string noun) : TemplateEditException($"Someone else changed this {noun} since you opened it. Open it again to see their changes.");

public class AdminTemplateVM
{
    public required TemplateMetaVM Template { get; init; }
    /// <summary>False for the built-in templates, and for one in the app's own folder, which an update would undo.</summary>
    public required bool CanEdit { get; init; }
    public required TemplateSharing Sharing { get; init; }
    public required IReadOnlyList<string> Warnings { get; init; }
    /// <summary>Null for a built-in template, which each client carries itself.</summary>
    public required JsonObject? Manifest { get; init; }
}

public record SaveTemplateRequest(JsonObject Manifest, string? Revision = null);
public record CopyTemplateRequest(string Name);
public record TemplateCheckVM(string? Problem, IReadOnlyList<string> Warnings);
public record TemplatePictureVM(string Name);

public class HolidayTemplateVM
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    /// <summary>A small picture as a <c>data:</c> address.</summary>
    public required string Thumbnail { get; init; }
    /// <summary>True once it is one of the server's own templates.</summary>
    public required bool Added { get; init; }
}
