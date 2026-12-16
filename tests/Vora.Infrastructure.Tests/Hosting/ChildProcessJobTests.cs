using System.Diagnostics;
using Vora.Transcoding.Hosting;

namespace Vora.Infrastructure.Tests.Hosting;

public class ChildProcessJobTests
{
    [Fact]
    public void Linux_never_uses_a_job()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        ChildProcessJob.Enter().Should().BeFalse();
        ChildProcessJob.ActiveChildren().Should().Be(0);
        ChildProcessJob.EndLeftoverTools(AppContext.BaseDirectory).Should().BeEmpty();
    }

    [Fact]
    public async Task On_windows_a_running_child_is_counted()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        ChildProcessJob.Enter().Should().BeTrue();

        using var child = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul") { UseShellExecute = false, CreateNoWindow = true })
            ?? throw new InvalidOperationException("cmd.exe did not start");
        ChildProcessJob.ActiveChildren().Should().BeGreaterThan(0);

        await child.WaitForExitAsync(TestContext.Current.CancellationToken);
    }
}
