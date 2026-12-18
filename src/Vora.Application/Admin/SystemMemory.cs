using System.Diagnostics;
using System.Globalization;

namespace Vora.Application.Admin;

public enum MemorySource
{
    Container,
    Process,
    Processes,
    SharedMemory
}

public record MemoryReading(long Bytes, MemorySource Source);

public interface IDatabaseMemoryReader
{
    Task<MemoryReading?> ReadAsync(CancellationToken cancellationToken = default);
}

public static class CgroupMemory
{
    public const string V2Current = "/sys/fs/cgroup/memory.current";
    public const string V2Stat = "/sys/fs/cgroup/memory.stat";
    public const string V1Usage = "/sys/fs/cgroup/memory/memory.usage_in_bytes";
    public const string V1Stat = "/sys/fs/cgroup/memory/memory.stat";

    public static long? InUse(string? usage, string? stat, bool v2)
    {
        if (!long.TryParse(usage?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var used) || used <= 0) return null;
        var inactive = StatValue(stat, v2 ? "inactive_file" : "total_inactive_file") ?? 0;
        return inactive < used ? used - inactive : used;
    }

    private static long? StatValue(string? stat, string key)
    {
        if (stat is null) return null;
        foreach (var line in stat.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[0] == key && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) return value;
        }
        return null;
    }
}

public static class ServerMemory
{
    public static MemoryReading Read()
    {
        if (OperatingSystem.IsLinux() && FromOwnCgroup() is long container) return new MemoryReading(container, MemorySource.Container);
        using var process = Process.GetCurrentProcess();
        return new MemoryReading(process.WorkingSet64, MemorySource.Process);
    }

    public static long Total() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    private static long? FromOwnCgroup()
    {
        try
        {
            if (File.Exists(CgroupMemory.V2Current))
                return CgroupMemory.InUse(File.ReadAllText(CgroupMemory.V2Current), ReadIfThere(CgroupMemory.V2Stat), v2: true);
            if (File.Exists(CgroupMemory.V1Usage))
                return CgroupMemory.InUse(File.ReadAllText(CgroupMemory.V1Usage), ReadIfThere(CgroupMemory.V1Stat), v2: false);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return null;
    }

    private static string? ReadIfThere(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
}
