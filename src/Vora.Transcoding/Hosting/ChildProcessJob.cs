using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Vora.Transcoding.Hosting;

public static class ChildProcessJob
{
    private static readonly string[] BundledTools = ["ffmpeg", "ffprobe", "comskip", "fpcalc", "dovi_tool", "whisper-cli"];
    private static readonly Lock Gate = new();
    private static IntPtr _job;

    public static bool Entered => _job != IntPtr.Zero;

    public static bool Enter()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        lock (Gate)
        {
            if (_job == IntPtr.Zero)
            {
                _job = CreateKillOnCloseJob();
            }

            return _job != IntPtr.Zero;
        }
    }

    public static int ActiveChildren()
    {
        if (!OperatingSystem.IsWindows() || _job == IntPtr.Zero)
        {
            return 0;
        }

        var size = (uint)Marshal.SizeOf<WindowsNative.JobObjectBasicAccountingInformation>();
        return WindowsNative.QueryInformationJobObject(_job, WindowsNative.BasicAccountingInfoClass, out var info, size, IntPtr.Zero)
            ? Math.Max(0, (int)info.ActiveProcesses - 1)
            : 0;
    }

    public static IReadOnlyList<string> EndLeftoverTools(string appFolder)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var toolsFolder = Path.Combine(appFolder, ToolPaths.ToolsFolderName) + Path.DirectorySeparatorChar;
        var ended = new List<string>();
        foreach (var tool in BundledTools)
        {
            foreach (var process in Process.GetProcessesByName(tool))
            {
                using (process)
                {
                    if (TryEndIfFrom(process, toolsFolder) is { } file)
                    {
                        ended.Add($"{file} (pid {process.Id})");
                    }
                }
            }
        }

        return ended;
    }

    private static string? TryEndIfFrom(Process process, string toolsFolder)
    {
        try
        {
            var file = process.MainModule?.FileName;
            if (file == null || !file.StartsWith(toolsFolder, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            process.Kill(entireProcessTree: true);
            return file;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static IntPtr CreateKillOnCloseJob()
    {
        var job = WindowsNative.CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var limits = new WindowsNative.JobObjectExtendedLimitInformation
        {
            BasicLimitInformation = new WindowsNative.JobObjectBasicLimitInformation { LimitFlags = WindowsNative.JobObjectLimitKillOnJobClose }
        };
        var size = (uint)Marshal.SizeOf<WindowsNative.JobObjectExtendedLimitInformation>();
        if (WindowsNative.SetInformationJobObject(job, WindowsNative.ExtendedLimitInfoClass, ref limits, size)
            && WindowsNative.AssignProcessToJobObject(job, WindowsNative.GetCurrentProcess()))
        {
            return job;
        }

        WindowsNative.CloseHandle(job);
        return IntPtr.Zero;
    }
}
