namespace Vora.Application.Settings;

public static class TranscodeFolder
{
    public const string LinuxDefault = "/transcode";

    public static string Default => DefaultFor(OperatingSystem.IsWindows(), WindowsProgramData());

    public static string Resolve(string? configured) =>
        Resolve(configured, OperatingSystem.IsWindows(), WindowsProgramData());

    internal static string DefaultFor(bool windows, string programData) =>
        windows ? Path.Combine(programData, "Vora", "transcode") : LinuxDefault;

    internal static string Resolve(string? configured, bool windows, string programData)
    {
        if (string.IsNullOrWhiteSpace(configured)) return DefaultFor(windows, programData);
        if (windows && configured == LinuxDefault) return DefaultFor(windows, programData);
        if (!windows && IsWindowsPath(configured)) return LinuxDefault;
        return configured;
    }

    private static bool IsWindowsPath(string path) =>
        (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':') || path.StartsWith(@"\\", StringComparison.Ordinal);

    private static string WindowsProgramData() =>
        OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) : string.Empty;
}
