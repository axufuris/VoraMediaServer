namespace Vora.Worker;

internal enum WorkerCommandKind
{
    SelfTest,
    Run,
    Version,
    Help,
    Invalid
}

internal sealed record WorkerCommand(WorkerCommandKind Kind, bool Json, IReadOnlyList<string> Configuration, string? Problem)
{
    public static WorkerCommand Invalid(string problem) => new(WorkerCommandKind.Invalid, false, [], problem);
}

internal static class WorkerCommandLine
{
    public const string SelfTest = "self-test";
    public const string Run = "run";

    public const string Usage = """
        Usage: Vora.Worker <command> [options]

        Commands:
          self-test    Find the GPUs, run the hardware tests and a test transcode on the
                       CPU and on each GPU that passed, and print a report. Exits 0 when
                       at least the CPU transcode works.
          run          Connect to a Vora server and run its transcodes (not available yet).

        Options:
          --json       Print the self-test report as JSON.
          --version    Print the worker's version.
          --help       Print this text.
          --Key=Value  Set a setting, e.g. --Vora:TempDirectory=/scratch.

        Settings also come from environment variables, e.g. Vora__TempDirectory.
        """;

    public const string RunNotAvailable =
        "The run command isn't available yet: connecting to a Vora server comes in a later version. Use self-test to check this machine.";

    public static WorkerCommand Parse(IReadOnlyList<string> args)
    {
        string? command = null;
        bool json = false;
        bool version = false;
        bool help = false;
        var configuration = new List<string>();

        foreach (var arg in args)
        {
            switch (arg)
            {
                case "--json":
                    json = true;
                    break;
                case "--version":
                    version = true;
                    break;
                case "--help" or "-h":
                    help = true;
                    break;
                case var setting when setting.StartsWith("--", StringComparison.Ordinal) && setting.IndexOf('=') > 2:
                    configuration.Add(setting);
                    break;
                case var option when option.StartsWith('-'):
                    return WorkerCommand.Invalid($"Unknown option: {option}");
                case var name when command is null:
                    command = name;
                    break;
                default:
                    return WorkerCommand.Invalid($"Unexpected argument: {arg}");
            }
        }

        if (help) return new WorkerCommand(WorkerCommandKind.Help, json, configuration, null);
        if (version) return new WorkerCommand(WorkerCommandKind.Version, json, configuration, null);
        return command switch
        {
            null => WorkerCommand.Invalid("No command given."),
            SelfTest => new WorkerCommand(WorkerCommandKind.SelfTest, json, configuration, null),
            Run => new WorkerCommand(WorkerCommandKind.Run, json, configuration, null),
            _ => WorkerCommand.Invalid($"Unknown command: {command}")
        };
    }
}
