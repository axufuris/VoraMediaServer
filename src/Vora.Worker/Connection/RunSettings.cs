using System.Globalization;
using Microsoft.Extensions.Configuration;
using Vora.Transcoding.Workers;

namespace Vora.Worker.Connection;

internal sealed record RunSettingsReading(RunSettings? Settings, IReadOnlyList<string> Problems);

internal sealed record RunSettings(
    Uri ServerUrl,
    string JoinToken,
    string WorkerName,
    int MaxGpuTranscodes,
    int MaxCpuTranscodes,
    IReadOnlyList<string> PathMappings,
    bool ListenToBooks = true)
{
    public const string ServerUrlKey = "Vora:ServerUrl";
    public const string JoinTokenKey = "Vora:JoinToken";
    public const string WorkerNameKey = "Vora:WorkerName";
    public const string MaxGpuTranscodesKey = "Vora:MaxGpuTranscodes";
    public const string MaxCpuTranscodesKey = "Vora:MaxCpuTranscodes";
    public const string ListenToBooksKey = "Vora:ListenToBooks";
    public const string PathMappingsKey = "Vora:PathMappings";
    public const int DefaultMaxGpuTranscodes = 2;
    public const int DefaultMaxCpuTranscodes = 0;

    private const string MappingSeparator = "=>";
    private const string ExampleUrl = "http://192.168.1.10:8080";

    public Uri HubUrl => new UriBuilder(ServerUrl)
    {
        Path = ServerUrl.AbsolutePath.TrimEnd('/') + WorkerProtocol.HubPath,
        Query = string.Empty,
        Fragment = string.Empty
    }.Uri;

    public static RunSettingsReading Read(IConfiguration configuration, string hostName)
    {
        var problems = new List<string>();

        var serverUrl = ServerUrlFrom(configuration[ServerUrlKey], problems);
        var joinToken = configuration[JoinTokenKey]?.Trim() ?? string.Empty;
        if (joinToken.Length == 0)
        {
            problems.Add($"{EnvironmentName(JoinTokenKey)} is not set: the same value as the server's Workers__JoinToken.");
        }
        var configuredName = configuration[WorkerNameKey]?.Trim();
        var name = string.IsNullOrEmpty(configuredName) ? hostName : configuredName;
        var maxGpu = SlotsFrom(configuration[MaxGpuTranscodesKey], MaxGpuTranscodesKey, DefaultMaxGpuTranscodes, problems);
        var maxCpu = SlotsFrom(configuration[MaxCpuTranscodesKey], MaxCpuTranscodesKey, DefaultMaxCpuTranscodes, problems);
        var listens = SwitchFrom(configuration[ListenToBooksKey], ListenToBooksKey, fallback: true, problems);
        var mappings = MappingsFrom(configuration[PathMappingsKey], problems);

        if (serverUrl is null || problems.Count > 0) return new RunSettingsReading(null, problems);
        return new RunSettingsReading(new RunSettings(serverUrl, joinToken, name, maxGpu, maxCpu, mappings, listens), []);
    }

    public static string Guidance(IReadOnlyList<string> problems) => $"""
        The run command can't start:
        {string.Join(Environment.NewLine, problems.Select(problem => "  - " + problem))}

        Set them as environment variables (Vora__ServerUrl=...) or on the command line (--Vora:ServerUrl=...).
        The server must have Workers__Enabled=true and the same Workers__JoinToken.
        self-test needs neither: it checks this machine without a server.
        """;

    public static string EnvironmentName(string key) => key.Replace(":", "__", StringComparison.Ordinal);

    private static Uri? ServerUrlFrom(string? value, List<string> problems)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            problems.Add($"{EnvironmentName(ServerUrlKey)} is not set: the Vora server's address, e.g. {ExampleUrl}.");
            return null;
        }
        if (Uri.TryCreate(text, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
        {
            return url;
        }
        problems.Add($"{EnvironmentName(ServerUrlKey)} must be an http:// or https:// address, e.g. {ExampleUrl}, not '{text}'.");
        return null;
    }

    private static int SlotsFrom(string? value, string key, int fallback, List<string> problems)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 0) return fallback;
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var slots)) return slots;
        problems.Add($"{EnvironmentName(key)} must be a whole number of 0 or more, not '{text}'.");
        return fallback;
    }

    private static bool SwitchFrom(string? value, string key, bool fallback, List<string> problems)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 0) return fallback;
        if (bool.TryParse(text, out var on)) return on;
        problems.Add($"{EnvironmentName(key)} must be true or false, not '{text}'.");
        return fallback;
    }

    private static IReadOnlyList<string> MappingsFrom(string? value, List<string> problems)
    {
        var mappings = new List<string>();
        if (string.IsNullOrWhiteSpace(value)) return mappings;

        foreach (var line in value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = line.IndexOf(MappingSeparator, StringComparison.Ordinal);
            var from = at < 0 ? string.Empty : line[..at].Trim();
            var to = at < 0 ? string.Empty : line[(at + MappingSeparator.Length)..].Trim();
            if (from.Length == 0 || to.Length == 0)
            {
                problems.Add($"{EnvironmentName(PathMappingsKey)}: '{line}' is not 'server path => worker path'.");
                continue;
            }
            mappings.Add($"{from} {MappingSeparator} {to}");
        }
        return mappings;
    }
}
