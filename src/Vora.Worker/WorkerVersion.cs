using System.Reflection;

namespace Vora.Worker;

internal sealed record WorkerVersion(string Version, string? Commit)
{
    public static WorkerVersion Current { get; } = Read(typeof(WorkerVersion).Assembly);

    public static WorkerVersion Read(Assembly assembly) =>
        Parse(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
              ?? assembly.GetName().Version?.ToString());

    public static WorkerVersion Parse(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion)) return new WorkerVersion("unknown", null);

        var plus = informationalVersion.IndexOf('+');
        var version = plus >= 0 ? informationalVersion[..plus] : informationalVersion;
        var commit = plus >= 0 ? informationalVersion[(plus + 1)..] : null;
        return new WorkerVersion(version, string.IsNullOrWhiteSpace(commit) || commit == "local" ? null : commit);
    }

    public string Describe() => Commit is null ? $"Vora transcode worker {Version}" : $"Vora transcode worker {Version} (commit {Commit})";
}
