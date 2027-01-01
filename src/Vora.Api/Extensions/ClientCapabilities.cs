namespace Vora.Api.Extensions;

public static class ClientCapabilities
{
    public const string Header = "X-Vora-Capabilities";
    public const string Audiobooks = "audiobooks";

    public static bool ClientShows(this HttpRequest request, string capability) =>
        request.Headers[Header]
            .SelectMany(value => (value ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Contains(capability, StringComparer.OrdinalIgnoreCase);
}
