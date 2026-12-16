using System.Text.Json;

namespace Vora.Application.Updates;

public sealed record UpdateAttempt(string From, string To, DateTimeOffset At)
{
    public const string FileName = "attempt.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static UpdateAttempt? Read(string updatesFolder)
    {
        try
        {
            return JsonSerializer.Deserialize<UpdateAttempt>(File.ReadAllBytes(Path.Combine(updatesFolder, FileName)), Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public Task WriteAsync(string updatesFolder, CancellationToken cancellationToken) =>
        File.WriteAllBytesAsync(Path.Combine(updatesFolder, FileName), JsonSerializer.SerializeToUtf8Bytes(this, Json), cancellationToken);
}
