using System.Security.Claims;
using Vora.Application.Media;
using Vora.Domain.Enums;

namespace Vora.Api.Extensions;

public static class ClientCapabilities
{
    public const string Header = "X-Vora-Capabilities";
    public const string Audiobooks = "audiobooks";
    public const string ReadingCalendar = "reading-calendar";
    public const string ReadingDiscovery = "reading-discovery";
    public const string ReadingWatchlist = "reading-watchlist";
    public const string ReadingPlaylists = "reading-playlists";
    public const string ReadingCollections = "reading-collections";
    public const string Ebooks = "ebooks";
    public const string Comics = "comics";

    public static bool ClientShowsLibrary(this HttpRequest request, string libraryType) => libraryType switch
    {
        nameof(LibraryType.Audiobook) => request.ClientShows(Audiobooks),
        nameof(LibraryType.EBook) => request.ClientShows(Ebooks),
        nameof(LibraryType.Comic) => request.ClientShows(Comics),
        _ => true
    };

    public static bool ShowsReadingDiscovery(this HttpRequest request, ClaimsPrincipal user) =>
        request.ClientShows(ReadingDiscovery) && !user.GetMediaAccessFilter().LimitsAnyTitle();

    public static bool ClientShows(this HttpRequest request, string capability) =>
        request.Headers[Header]
            .SelectMany(value => (value ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Contains(capability, StringComparer.OrdinalIgnoreCase);
}
