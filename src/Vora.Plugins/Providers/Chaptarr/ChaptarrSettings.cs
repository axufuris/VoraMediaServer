using System.Text.Json;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Catalog;
using Vora.Plugins.Providers.RequestServers;

namespace Vora.Plugins.Providers.Chaptarr;

internal sealed record ChaptarrSettings
{
    public string? EBookRootFolder { get; init; }
    public string? AudiobookRootFolder { get; init; }
    public int? EBookQualityProfile { get; init; }
    public int? AudiobookQualityProfile { get; init; }
    public int? ChosenQualityProfile { get; init; }
    public JsonElement Values { get; init; }
    public bool MonitorNewBooks { get; init; }
    public bool SearchOnAdd { get; init; }

    public static ChaptarrSettings Read(string? json)
    {
        var settings = RequestServerJson.Settings(json);
        return new ChaptarrSettings
        {
            EBookRootFolder = settings.Text("ebookRootFolderPath"),
            AudiobookRootFolder = settings.Text("audiobookRootFolderPath"),
            EBookQualityProfile = Profile(settings, "ebookQualityProfileId"),
            AudiobookQualityProfile = Profile(settings, "audiobookQualityProfileId"),
            ChosenQualityProfile = Profile(settings, "qualityProfileId"),
            Values = settings,
            MonitorNewBooks = settings.Flag("monitorNewBooks") ?? false,
            SearchOnAdd = settings.Flag("searchOnAdd") ?? true,
        };
    }

    public string? RootFolder(BookFormat format) => format == BookFormat.EBook ? EBookRootFolder : AudiobookRootFolder;
    public int? QualityProfile(BookFormat format) => format == BookFormat.EBook ? EBookQualityProfile : AudiobookQualityProfile;

    public IReadOnlyList<BookFormat> FormatsFor(ReadingRequest request) => RequestedFormats.For(Values, request);

    private static int? Profile(JsonElement settings, string name) => settings.Whole(name) is > 0 and var id ? id : null;
}
