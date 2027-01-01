using System.Text.Encodings.Web;
using System.Text.Json;

namespace Vora.Application.Books.Reading;

public sealed record EbookPlaceFound(string Locator, double Progress);

public interface IEbookPlaces
{
    Task<EbookPlaceFound?> FindAsync(Guid bookId, double progress, CancellationToken cancellationToken = default);
}

public sealed class EbookPlaces(IEbookOpener opener) : IEbookPlaces
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task<EbookPlaceFound?> FindAsync(Guid bookId, double progress, CancellationToken cancellationToken = default)
    {
        var opening = await opener.FindReadableFileAsync(bookId, cancellationToken);
        return opening.FileId is { } fileId && await opener.OpenAsync(bookId, fileId, cancellationToken) is { } book ? At(book.Positions, progress) : null;
    }

    public static EbookPlaceFound? At(EbookPositions positions, double progress)
    {
        if (positions.Positions.LastOrDefault(position => position.Locations.TotalProgression <= progress) is not { } place) return null;
        var locator = JsonSerializer.Serialize(new
        {
            href = place.Href,
            type = place.Type,
            locations = new { position = place.Locations.Position, progression = place.Locations.Progression, totalProgression = place.Locations.TotalProgression }
        }, Json);
        return new EbookPlaceFound(locator, EbookRules.Progress(place.Locations.TotalProgression));
    }
}
