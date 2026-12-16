using System.Text.Json;

namespace Vora.Transcoding.Updates;

public sealed record UpdateManifest(string Product, string Version, string File, long Size, string Sha256, string? Notes, string? MinFrom)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static UpdateManifest? Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            var manifest = JsonSerializer.Deserialize<UpdateManifest>(json, Json);
            return manifest is not null && manifest.IsComplete() ? manifest : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    private bool IsComplete() =>
        !string.IsNullOrWhiteSpace(Product)
        && !string.IsNullOrWhiteSpace(Version)
        && !string.IsNullOrWhiteSpace(File)
        && Size > 0
        && Sha256 is { Length: 64 }
        && Sha256.All(Uri.IsHexDigit);
}
