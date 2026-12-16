using System.Diagnostics;

namespace Vora.Transcoding.Hosting.Setup;

internal sealed record ToolCommand(string Tool, IReadOnlyList<string> Arguments, IReadOnlyList<int> AcceptedExitCodes)
{
    public static ToolCommand Sc(params string[] arguments) => new("sc.exe", arguments, [0]);

    public static ToolCommand Icacls(params string[] arguments) => new("icacls.exe", arguments, [0]);

    public static ToolCommand Netsh(params string[] arguments) => new("netsh.exe", arguments, [0]);

    public ToolCommand Accepting(params int[] exitCodes) => this with { AcceptedExitCodes = [.. AcceptedExitCodes, .. exitCodes] };

    public string Describe() => $"{Path.GetFileName(Tool)} {string.Join(' ', Arguments.Take(2))}";
}

internal sealed class ToolRunner(TextWriter output)
{
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(120);

    public string Run(ToolCommand command)
    {
        var start = new ProcessStartInfo(Path.IsPathRooted(command.Tool) ? command.Tool : Path.Combine(Environment.SystemDirectory, command.Tool))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in command.Arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new ServiceSetupException($"{command.Tool} did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(ToolTimeout))
        {
            process.Kill();
            throw new ServiceSetupException($"{command.Describe()} did not finish within {ToolTimeout.TotalSeconds:0} s.");
        }
        var said = string.Join(' ', $"{stdout.Result} {stderr.Result}".Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (!command.AcceptedExitCodes.Contains(process.ExitCode))
        {
            throw new ServiceSetupException($"{command.Describe()} exited with {process.ExitCode}: {said}");
        }
        output.WriteLine($"{command.Describe()}: done.");
        return said;
    }
}

internal sealed class ServiceSetupException(string message) : Exception(message);
