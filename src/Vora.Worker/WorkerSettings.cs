using Microsoft.Extensions.Configuration;

namespace Vora.Worker;

internal sealed record WorkerSettings(string TempDirectory)
{
    public const string TempDirectoryKey = "Vora:TempDirectory";

    public static WorkerSettings From(IConfiguration configuration) => new(TempDirectoryFrom(configuration[TempDirectoryKey]));

    public static string TempDirectoryFrom(string? configured) =>
        string.IsNullOrWhiteSpace(configured) ? Path.Combine(Path.GetTempPath(), "vora-worker") : configured.Trim();
}
