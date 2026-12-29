using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vora.Application.Integrations;

public sealed class StringOrNumberJsonConverter : JsonConverter<string>
{
    public override bool HandleNull => true;

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString() ?? string.Empty,
        JsonTokenType.Number when reader.TryGetInt64(out var number) && number > 0 => number.ToString(CultureInfo.InvariantCulture),
        JsonTokenType.Number => throw new JsonException("Expected a whole number above zero."),
        JsonTokenType.Null => string.Empty,
        _ => throw new JsonException("Expected a string or a number.")
    };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}
