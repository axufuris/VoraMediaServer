using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Vora.Worker.Connection;

namespace Vora.Worker.Setup;

internal sealed record SettingsWrite(bool Written, IReadOnlyList<string> Problems);

internal static class SettingsWriter
{
    public const string JoinTokenVariable = "VORA_SETUP_JOIN_TOKEN";
    public const string PathMappingsKey = "PathMappings";

    private const string Section = "Vora";
    private static readonly string[] Keys = ["ServerUrl", "WorkerName", "MaxGpuTranscodes", "MaxCpuTranscodes", "ListenToBooks", PathMappingsKey, "TempDirectory", "FollowServerVersion"];
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static SettingsWrite Write(string settingsFile, IEnumerable<string> valueLines, string? joinToken, string hostName)
    {
        var problems = new List<string>();
        var values = Parse(valueLines, problems);
        if (problems.Count > 0) return new SettingsWrite(false, problems);

        var document = Load(settingsFile, problems);
        if (document is null) return new SettingsWrite(false, problems);

        var vora = document[Section] as JsonObject ?? new JsonObject();
        document[Section] = vora;
        foreach (var (key, value) in values) vora[key] = value;
        if (!string.IsNullOrWhiteSpace(joinToken)) vora["JoinToken"] = joinToken.Trim();

        var json = document.ToJsonString(Indented);
        var reading = RunSettings.Read(ConfigurationOf(json), hostName);
        if (reading.Settings is null) return new SettingsWrite(false, reading.Problems);

        var folder = Path.GetDirectoryName(Path.GetFullPath(settingsFile)) ?? ".";
        Directory.CreateDirectory(folder);
        var staged = Path.Combine(folder, $".{Path.GetFileName(settingsFile)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(staged, json);
        File.Move(staged, settingsFile, overwrite: true);
        return new SettingsWrite(true, []);
    }

    private static List<KeyValuePair<string, string>> Parse(IEnumerable<string> lines, List<string> problems)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var mappings = new List<string>();
        var mappingsGiven = false;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            var at = line.IndexOf('=', StringComparison.Ordinal);
            var key = at <= 0 ? string.Empty : line[..at].Trim();
            if (!Keys.Contains(key, StringComparer.Ordinal))
            {
                problems.Add($"'{line}' is not one of {string.Join(", ", Keys)} followed by =.");
                continue;
            }
            var value = line[(at + 1)..].Trim();
            if (key == PathMappingsKey)
            {
                mappingsGiven = true;
                if (value.Length > 0) mappings.Add(value);
                continue;
            }
            values[key] = value;
        }
        if (mappingsGiven) values[PathMappingsKey] = string.Join("\n", mappings);
        return values.OrderBy(pair => Array.IndexOf(Keys, pair.Key)).ToList();
    }

    private static JsonObject? Load(string settingsFile, List<string> problems)
    {
        if (!File.Exists(settingsFile)) return new JsonObject();
        try
        {
            return JsonNode.Parse(File.ReadAllText(settingsFile)) as JsonObject ?? throw new JsonException("not an object");
        }
        catch (JsonException ex)
        {
            problems.Add($"{settingsFile} is not valid JSON ({ex.Message}); fix or delete it and run setup again.");
            return null;
        }
    }

    private static IConfiguration ConfigurationOf(string json)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        return new ConfigurationBuilder().AddJsonStream(stream).Build();
    }
}
