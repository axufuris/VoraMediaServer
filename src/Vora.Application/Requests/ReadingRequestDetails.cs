using System.Text.Json;
using Vora.Plugins.Dtos;

namespace Vora.Application.Requests;

public sealed record ReadingRequestDetails
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string? Author { get; init; }
    public int? Year { get; init; }
    public bool BothFormats { get; init; }
    public bool OnlyAskedFormats { get; init; }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static ReadingRequestDetails Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new ReadingRequestDetails();
        try
        {
            return JsonSerializer.Deserialize<ReadingRequestDetails>(json, Json) ?? new ReadingRequestDetails();
        }
        catch (JsonException)
        {
            return new ReadingRequestDetails();
        }
    }

    public IReadOnlyList<BookFormat> FormatsFor(string type) =>
        BothFormats && RequestTypes.IsBook(type) ? [BookFormat.EBook, BookFormat.Audiobook] : RequestTypes.Formats(type);
}
