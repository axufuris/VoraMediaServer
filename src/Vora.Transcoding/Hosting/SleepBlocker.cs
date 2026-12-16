using System.Runtime.Versioning;

namespace Vora.Transcoding.Hosting;

public interface ISleepBlocker : IDisposable
{
    bool Holding { get; }

    void Hold(bool busy);
}

public sealed class SleepBlocker : ISleepBlocker
{
    private readonly IntPtr _request;

    public SleepBlocker(string reason)
    {
        _request = OperatingSystem.IsWindows() ? Create(reason) : IntPtr.Zero;
    }

    public bool Holding { get; private set; }

    public void Hold(bool busy)
    {
        if (!OperatingSystem.IsWindows() || _request == IntPtr.Zero || busy == Holding)
        {
            return;
        }

        var changed = busy
            ? WindowsNative.PowerSetRequest(_request, WindowsNative.PowerRequestSystemRequired)
            : WindowsNative.PowerClearRequest(_request, WindowsNative.PowerRequestSystemRequired);
        if (changed)
        {
            Holding = busy;
        }
    }

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows() || _request == IntPtr.Zero)
        {
            return;
        }

        Hold(false);
        WindowsNative.CloseHandle(_request);
    }

    [SupportedOSPlatform("windows")]
    private static IntPtr Create(string reason)
    {
        var context = new WindowsNative.ReasonContext
        {
            Version = WindowsNative.PowerRequestContextVersion,
            Flags = WindowsNative.PowerRequestContextSimpleString,
            SimpleReasonString = reason
        };
        var request = WindowsNative.PowerCreateRequest(ref context);
        return request == new IntPtr(-1) ? IntPtr.Zero : request;
    }
}
