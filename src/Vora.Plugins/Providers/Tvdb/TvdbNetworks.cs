using System.Text.Json;
using Vora.Plugins.Dtos;

namespace Vora.Plugins.Providers.Tvdb;

internal static class TvdbNetworks
{
    private static readonly string[] SeriesFields = ["originalNetwork", "latestNetwork"];

    public static List<NetworkResult> From(JsonElement series)
    {
        var networks = new List<NetworkResult>();
        foreach (var field in SeriesFields)
        {
            if (!series.TryGetProperty(field, out var company) || company.ValueKind != JsonValueKind.Object) continue;
            var name = company.TryGetProperty("name", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;
            if (string.IsNullOrEmpty(name) || networks.Any(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
            networks.Add(new NetworkResult { Name = name });
        }
        return networks;
    }
}
