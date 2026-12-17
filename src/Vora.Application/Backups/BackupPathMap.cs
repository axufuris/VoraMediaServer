namespace Vora.Application.Backups;

public sealed class BackupPathMapping
{
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
}

public sealed class BackupPathMap
{
    public static readonly BackupPathMap None = new(Array.Empty<BackupPathMapping>());

    private readonly List<(string From, string To)> _mappings;

    public BackupPathMap(IEnumerable<BackupPathMapping> mappings)
    {
        _mappings = mappings
            .Where(m => !string.IsNullOrWhiteSpace(m.From) && !string.IsNullOrWhiteSpace(m.To))
            .Select(m => (From: Slashed(m.From.Trim()).TrimEnd('/'), To: m.To.Trim()))
            .Where(m => !string.Equals(m.From, Slashed(m.To).TrimEnd('/'), StringComparison.Ordinal))
            .OrderByDescending(m => m.From.Length)
            .ToList();
    }

    public bool IsEmpty => _mappings.Count == 0;

    public string Map(string path)
    {
        var slashed = Slashed(path);
        foreach (var (from, to) in _mappings)
        {
            var rest = RestAfter(slashed, from);
            if (rest == null) continue;
            var separator = UsesBackslashes(to) ? '\\' : '/';
            return to.TrimEnd('/', '\\') + rest.Replace('/', separator);
        }
        return path;
    }

    public string? MapOrNull(string? path) => path == null ? null : Map(path);

    public List<string> MapAll(IEnumerable<string> paths) => paths.Select(Map).ToList();

    private static string? RestAfter(string path, string from)
    {
        var comparison = IsWindowsPath(from) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (path.Length == from.Length) return string.Equals(path, from, comparison) ? string.Empty : null;
        if (path.Length < from.Length || path[from.Length] != '/') return null;
        return path.StartsWith(from, comparison) ? path[from.Length..] : null;
    }

    private static string Slashed(string path) => path.Replace('\\', '/');

    private static bool IsWindowsPath(string path) =>
        (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0])) || path.StartsWith("//", StringComparison.Ordinal);

    private static bool UsesBackslashes(string path) => path.Contains('\\') || IsWindowsPath(Slashed(path));
}
