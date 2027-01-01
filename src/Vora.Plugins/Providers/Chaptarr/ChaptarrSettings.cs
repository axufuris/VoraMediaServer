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
    public bool AddAudiobook { get; init; }
    public bool AddEBook { get; init; }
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
            AddAudiobook = settings.Flag("ebookRequestAddsAudiobook") ?? false,
            AddEBook = settings.Flag("audiobookRequestAddsEbook") ?? false,
            MonitorNewBooks = settings.Flag("monitorNewBooks") ?? false,
            SearchOnAdd = settings.Flag("searchOnAdd") ?? true,
        };
    }

    public string? RootFolder(BookFormat format) => format == BookFormat.EBook ? EBookRootFolder : AudiobookRootFolder;
    public int? QualityProfile(BookFormat format) => format == BookFormat.EBook ? EBookQualityProfile : AudiobookQualityProfile;

    public IReadOnlyList<BookFormat> FormatsFor(ReadingRequest request)
    {
        var asked = request.Formats.Count == 0 ? [BookFormat.EBook] : request.Formats.Distinct().ToList();
        if (request.OnlyTheseFormats || asked.Count != 1) return asked;
        var other = asked[0] == BookFormat.EBook ? AddAudiobook : AddEBook;
        return other ? [asked[0], asked[0] == BookFormat.EBook ? BookFormat.Audiobook : BookFormat.EBook] : asked;
    }

    private static int? Profile(JsonElement settings, string name) => settings.Whole(name) is > 0 and var id ? id : null;
}
