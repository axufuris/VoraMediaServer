using Vora.Application.Media;
using Vora.Domain.Enums;

namespace Vora.Api.Extensions;

public static class CollectionAccess
{
    private static readonly IReadOnlyList<LibraryType> Reading = [LibraryType.EBook, LibraryType.Audiobook, LibraryType.Comic];

    public static MediaAccessFilter GetCollectionAccess(this HttpRequest request) =>
        request.HttpContext.User.GetMediaAccessFilter(request.ClientShows(ClientCapabilities.ReadingCollections)
            ? Reading.Where(type => request.ClientShowsLibrary(type.ToString())).ToList()
            : []);
}
