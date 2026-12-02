using System.Text;

namespace Vora.Application.FileSystem;

public static class SafeFileName
{
    public const int DefaultMaxUtf8Bytes = 200;

    private const char OneDotLeader = '\u2024';
    private const char ReplacementCharacter = '\uFFFD';
    private const string Ellipsis = "\u2026";

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string Make(string? name, int maxUtf8Bytes = DefaultMaxUtf8Bytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxUtf8Bytes, Encoding.UTF8.GetByteCount(Ellipsis));

        var mapped = WithoutDotRuns(MapCharacters(name ?? string.Empty)).TrimEnd('.', ' ');
        if (mapped.Length == 0) return "_";

        return Cap(AvoidReservedName(mapped), maxUtf8Bytes);
    }

    public static string Readable(string safeName)
    {
        var shown = new StringBuilder(safeName.Length);
        foreach (var c in safeName)
        {
            shown.Append(c switch
            {
                '：' => ':',
                '？' => '?',
                '＊' => '*',
                '＂' => '"',
                '＜' => '<',
                '＞' => '>',
                '｜' => '|',
                '＼' => '\\',
                '／' => '/',
                OneDotLeader => '.',
                _ => c
            });
        }
        return shown.ToString();
    }

    private static string MapCharacters(string name)
    {
        var safe = new StringBuilder(name.Length);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (c < ' ') continue;

            if (char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]))
            {
                safe.Append(c).Append(name[++i]);
                continue;
            }

            safe.Append(c switch
            {
                ':' => '\uFF1A',
                '?' => '\uFF1F',
                '*' => '\uFF0A',
                '"' => '\uFF02',
                '<' => '\uFF1C',
                '>' => '\uFF1E',
                '|' => '\uFF5C',
                '\\' => '\uFF3C',
                '/' => '\uFF0F',
                _ when char.IsSurrogate(c) => ReplacementCharacter,
                _ => c
            });
        }
        return safe.ToString();
    }

    private static string WithoutDotRuns(string name)
    {
        if (!name.Contains("..", StringComparison.Ordinal)) return name;

        var safe = name.ToCharArray();
        for (var i = 0; i < safe.Length - 1; i++)
        {
            if (safe[i] == '.' && safe[i + 1] == '.') safe[i] = OneDotLeader;
        }
        return new string(safe);
    }

    private static string AvoidReservedName(string name)
    {
        var dot = name.IndexOf('.');
        var beforeDot = dot < 0 ? name : name[..dot];
        if (!ReservedNames.Contains(beforeDot.Trim())) return name;

        return dot < 0 ? name + "_" : beforeDot + OneDotLeader + name[(dot + 1)..];
    }

    private static string Cap(string name, int maxUtf8Bytes)
    {
        if (Encoding.UTF8.GetByteCount(name) <= maxUtf8Bytes) return name;

        var budget = maxUtf8Bytes - Encoding.UTF8.GetByteCount(Ellipsis);
        var kept = new StringBuilder();
        var used = 0;
        foreach (var rune in name.EnumerateRunes())
        {
            if (used + rune.Utf8SequenceLength > budget) break;
            kept.Append(rune.ToString());
            used += rune.Utf8SequenceLength;
        }
        return kept.Append(Ellipsis).ToString();
    }
}
