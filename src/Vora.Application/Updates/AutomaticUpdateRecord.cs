using System.Text.Json;
using Vora.Transcoding.Updates;

namespace Vora.Application.Updates;

public sealed record AutomaticUpdateRecord(string Version, DateTimeOffset At, string? Failure)
{
    public const string FileName = "automatic.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static AutomaticUpdateRecord? Read(string updatesFolder)
    {
        try
        {
            return JsonSerializer.Deserialize<AutomaticUpdateRecord>(File.ReadAllBytes(Path.Combine(updatesFolder, FileName)), Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Write(string updatesFolder)
    {
        Directory.CreateDirectory(updatesFolder);
        File.WriteAllBytes(Path.Combine(updatesFolder, FileName), JsonSerializer.SerializeToUtf8Bytes(this, Json));
    }

    public bool ReachedBy(string runningVersion) =>
        ReleaseVersion.Parse(runningVersion) is { } running && ReleaseVersion.Parse(Version) is { } wanted && running >= wanted;

    public static bool FailedBefore(string updatesFolder, string version, string runningVersion)
    {
        if (Read(updatesFolder) is { } automatic && automatic.Version == version && !automatic.ReachedBy(runningVersion)) return true;
        return UpdateAttempt.Read(updatesFolder) is { } attempt
               && attempt.To == version
               && attempt.From == runningVersion
               && attempt.To != runningVersion;
    }
}
