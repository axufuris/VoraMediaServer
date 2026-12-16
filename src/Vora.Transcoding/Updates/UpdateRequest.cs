using System.Text.Json;

namespace Vora.Transcoding.Updates;

public sealed record UpdateRequest(string Product, string Version)
{
    public const string FileName = "request.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static UpdateRequest? Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            var request = JsonSerializer.Deserialize<UpdateRequest>(json, Json);
            return request is not null && UpdateProducts.IsKnown(request.Product) && ReleaseVersion.Parse(request.Version) is not null
                ? request
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    public string ManifestName => UpdateProducts.ManifestName(Product);

    public string SignatureName => UpdateProducts.SignatureName(Product);

    public string InstallerName => UpdateProducts.InstallerName(Product, Version);
}
