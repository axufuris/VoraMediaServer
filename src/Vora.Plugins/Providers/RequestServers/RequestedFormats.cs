using System.Text.Json;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.RequestServers;

internal static class RequestedFormats
{
    public static IReadOnlyList<BookFormat> For(JsonElement settings, ReadingRequest request)
    {
        var asked = request.Formats.Count == 0 ? [BookFormat.EBook] : request.Formats.Distinct().ToList();
        if (request.OnlyTheseFormats || asked.Count != 1) return asked;
        var isEBook = asked[0] == BookFormat.EBook;
        return settings.Flag(isEBook ? "ebookRequestAddsAudiobook" : "audiobookRequestAddsEbook") == true
            ? [asked[0], isEBook ? BookFormat.Audiobook : BookFormat.EBook]
            : asked;
    }
}
