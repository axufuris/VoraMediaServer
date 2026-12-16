using Vora.Transcoding.Workers;

namespace Vora.Worker.Jobs;

internal sealed record ResolvedInput(string Input, bool OverHttp, string Description);

internal static class JobInputs
{
    private const string MappingSeparator = "=>";
    private static readonly char[] Separators = ['/', '\\'];

    public static ResolvedInput Resolve(JobInput source, IReadOnlyList<string> mappings, Func<string, long?> sizeOf, Func<string, Uri> serverAddress) =>
        Resolve(source, mappings, sizeOf, serverAddress, OperatingSystem.IsWindows());

    public static ResolvedInput Resolve(JobInput source, IReadOnlyList<string> mappings, Func<string, long?> sizeOf, Func<string, Uri> serverAddress, bool windows)
    {
        var local = Map(source.ServerPath, mappings, windows);
        var size = source.SizeBytes >= 0 ? sizeOf(local) : null;
        if (size is { } found && found == source.SizeBytes)
        {
            return new ResolvedInput(local, false, $"{local} on this worker");
        }

        var why = size is null ? $"{local} is not on this worker" : $"{local} on this worker is {size} bytes, not {source.SizeBytes}";
        return new ResolvedInput(serverAddress(source.Url).AbsoluteUri, true, $"the server over HTTP ({why})");
    }

    public static string Map(string serverPath, IReadOnlyList<string> mappings) => Map(serverPath, mappings, OperatingSystem.IsWindows());

    public static string Map(string serverPath, IReadOnlyList<string> mappings, bool windows)
    {
        var mapped = MapPrefix(serverPath, mappings);
        return windows && mapped is not null ? mapped.Replace('/', '\\') : mapped ?? serverPath;
    }

    private static string? MapPrefix(string serverPath, IReadOnlyList<string> mappings)
    {
        string? bestFrom = null;
        string? bestTo = null;
        foreach (var mapping in mappings)
        {
            var at = mapping.IndexOf(MappingSeparator, StringComparison.Ordinal);
            if (at <= 0) continue;
            var from = mapping[..at].Trim().TrimEnd(Separators);
            var to = mapping[(at + MappingSeparator.Length)..].Trim().TrimEnd(Separators);
            if (from.Length == 0 || to.Length == 0 || !Covers(from, serverPath)) continue;
            if (bestFrom is null || from.Length > bestFrom.Length)
            {
                bestFrom = from;
                bestTo = to;
            }
        }
        return bestFrom is null || bestTo is null ? null : bestTo + serverPath[bestFrom.Length..];
    }

    public static long? SizeOnDisk(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? file.Length : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool Covers(string from, string serverPath) =>
        serverPath.StartsWith(from, StringComparison.Ordinal)
        && (serverPath.Length == from.Length || Separators.Contains(serverPath[from.Length]));
}
