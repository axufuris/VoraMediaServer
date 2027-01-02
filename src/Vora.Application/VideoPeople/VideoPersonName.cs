using System.Text;

namespace Vora.Application.VideoPeople;

public static class VideoPersonName
{
    public const int MaxLength = 120;

    public static string Clean(string? name) =>
        string.Join(' ', (name ?? string.Empty).Normalize(NormalizationForm.FormC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string KeyOf(string name) => Clean(name).ToLowerInvariant();
}
