namespace Vora.Application.LibraryMigration;

public static class ImportedWatchStates
{
    public static DateTime Stamp(DateTime at) => new(at.Ticks - at.Ticks % TimeSpan.TicksPerSecond, at.Kind);

    public static bool CameFromAnImport(DateTime lastPlayedAt) => lastPlayedAt.Ticks % TimeSpan.TicksPerSecond == 0;
}
