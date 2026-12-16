using System.Diagnostics;

namespace Vora.Updater;

internal interface IInstallerLauncher
{
    void Launch(string installer, string logFile);
}

internal sealed class ProcessInstallerLauncher : IInstallerLauncher
{
    public static IReadOnlyList<string> Arguments(string logFile) =>
        ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", $"/LOG={logFile}"];

    public void Launch(string installer, string logFile)
    {
        var start = new ProcessStartInfo(installer)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(installer) ?? string.Empty
        };
        foreach (var argument in Arguments(logFile)) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{installer} did not start.");
    }
}
