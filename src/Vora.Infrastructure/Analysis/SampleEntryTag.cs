using System.Text.Json;

namespace Vora.Infrastructure.Analysis;

public static class SampleEntryTag
{
    private const string NoTag = "[0][0][0][0]";

    public static string? Read(JsonElement stream)
    {
        if (!stream.TryGetProperty("codec_tag_string", out var value) || value.ValueKind != JsonValueKind.String) return null;
        var tag = value.GetString()?.Trim();
        if (string.IsNullOrEmpty(tag) || tag == NoTag || tag.Length > 8) return null;
        return tag;
    }
}
