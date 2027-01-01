using System.Text.Json;
using System.Text.Json.Serialization;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Books;

public sealed record PreservedReading(UserReadingState? State, List<ReadingHistoryEntry> History, List<UserAnnotation> Annotations)
{
    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string? ToJson() => State == null && History.Count == 0 && Annotations.Count == 0 ? null : JsonSerializer.Serialize(this, Options);

    public static PreservedReading? From(string? json) => string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<PreservedReading>(json, Options);
}
