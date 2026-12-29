using System.Text.RegularExpressions;

namespace Vora.Plugins.Providers.Local;

public sealed record ShowFolderName(string Title, int? Year, string? Provider, string? ProviderId);

public static partial class ShowFolderTitle
{
    public static string SeriesFolderName(string filePath)
    {
        var parent = Path.GetDirectoryName(filePath);
        if (string.IsNullOrEmpty(parent)) return string.Empty;

        var directory = new DirectoryInfo(parent);
        return directory.Name.StartsWith("Season", StringComparison.OrdinalIgnoreCase)
            || directory.Name.StartsWith("Specials", StringComparison.OrdinalIgnoreCase)
            ? directory.Parent?.Name ?? directory.Name
            : directory.Name;
    }

    public static ShowFolderName Read(string seriesFolderName)
    {
        var match = Pattern().Match(seriesFolderName);
        var title = match.Success && match.Groups["SeriesTitle"].Success ? match.Groups["SeriesTitle"].Value.Trim() : seriesFolderName;
        int? year = match.Groups["Year"].Success && int.TryParse(match.Groups["Year"].Value, out var parsed) ? parsed : null;
        var provider = match.Groups["Provider"].Success ? match.Groups["Provider"].Value.ToLowerInvariant() : null;
        var providerId = match.Groups["ProviderId"].Success ? match.Groups["ProviderId"].Value : null;
        if (year == null && ReleaseNames.Read(title) is { } release)
        {
            title = release.Title;
            year = release.Year;
        }

        return new ShowFolderName(title, year, provider, providerId);
    }

    public static string? OfEpisodeFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;

        var title = Read(SeriesFolderName(filePath)).Title;
        return string.IsNullOrWhiteSpace(title) ? null : title;
    }

    [GeneratedRegex(@"^(?<SeriesTitle>.+?)(?:\s*\((?<Year>\d{4})\))?(?:\s*\[(?<Provider>imdb|tmdb|tvdb)-(?<ProviderId>[^\]]+)\])?$", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();
}
