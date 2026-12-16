using System.Reflection;
using Vora.Transcoding.Updates;

namespace Vora.Updater;

internal sealed record UpdaterOptions(
    string Product,
    string UpdatesFolder,
    string WorkRoot,
    string RunningVersion,
    string PublicKey,
    bool SecureWorkFolders)
{
    public const int KeptRuns = 3;

    public string ServiceName => Product == UpdateProducts.Worker ? "VoraWorkerUpdate" : "VoraUpdate";

    public static string DefaultWorkRoot(string product) =>
        Path.Combine(Path.GetTempPath(), product == UpdateProducts.Worker ? "VoraWorkerUpdate" : "VoraUpdate");

    public static string OwnVersion()
    {
        var text = typeof(UpdaterOptions).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;
        var plus = text.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 ? text[..plus] : text;
    }
}

internal sealed record UpdaterCommandLine(UpdaterOptions? Options, bool AsService, string? Error)
{
    public const string Usage = "Usage: Vora.Updater --product server|worker --updates <folder> [--work <folder>] [--service]";

    public static UpdaterCommandLine Parse(IReadOnlyList<string> args)
    {
        string? product = null;
        string? updates = null;
        string? work = null;
        var asService = false;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--service":
                    asService = true;
                    break;
                case "--product" when i + 1 < args.Count:
                    product = args[++i];
                    break;
                case "--updates" when i + 1 < args.Count:
                    updates = args[++i];
                    break;
                case "--work" when i + 1 < args.Count:
                    work = args[++i];
                    break;
                default:
                    return Fail($"Unknown or incomplete argument {args[i]}.");
            }
        }

        if (!UpdateProducts.IsKnown(product) || product is null) return Fail("--product must be server or worker.");
        if (string.IsNullOrWhiteSpace(updates) || !Path.IsPathFullyQualified(updates)) return Fail("--updates must be a full path.");
        if (work is not null && !Path.IsPathFullyQualified(work)) return Fail("--work must be a full path.");

        var options = new UpdaterOptions(
            product,
            updates,
            work ?? UpdaterOptions.DefaultWorkRoot(product),
            UpdaterOptions.OwnVersion(),
            UpdateSignature.VoraPublicKey,
            SecureWorkFolders: asService);
        return new UpdaterCommandLine(options, asService, null);
    }

    private static UpdaterCommandLine Fail(string error) => new(null, false, error);
}
