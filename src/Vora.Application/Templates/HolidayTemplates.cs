namespace Vora.Application.Templates;

/// <summary>The holiday templates that come with Vora. None is used until an admin adds it.</summary>
public static class HolidayTemplates
{
    private const string PictureName = "picture-holiday.jpg";

    /// <summary>In the order of the year.</summary>
    public static readonly IReadOnlyList<string> Ids =
    [
        "new-year", "valentines-day", "st-patricks-day", "easter", "independence-day", "halloween", "thanksgiving", "christmas",
    ];

    public static Dictionary<string, byte[]> Read(string id) => new(StringComparer.Ordinal)
    {
        [TemplateFiles.Manifest] = ReadFile(id, TemplateFiles.Manifest),
        [TemplateFiles.AssetsFolder + PictureName] = ReadFile(id, PictureName),
    };

    public static string Thumbnail(string id) => "data:image/jpeg;base64," + Convert.ToBase64String(ReadFile(id, "thumbnail.jpg"));

    private static byte[] ReadFile(string id, string name)
    {
        using var file = typeof(HolidayTemplates).Assembly.GetManifestResourceStream($"Holidays/{id}/{name}")
            ?? throw new InvalidOperationException($"The holiday template file {id}/{name} is missing from this build.");
        using var buffer = new MemoryStream();
        file.CopyTo(buffer);
        return buffer.ToArray();
    }
}
