using Vora.Transcoding.Updates;

namespace Vora.Application.Updates;

public sealed record FoundUpdate(string Version, string? ReleasePage, UpdateManifest Manifest, byte[] ManifestBytes, byte[] Signature);

public sealed record UpdateCheck(DateTimeOffset At, FoundUpdate? Found, string? Problem, string? ETag);

public sealed record UpdateProgress(string Version, string Stage, string? Failure);

public sealed class ServerUpdateState
{
    private UpdateCheck? _check;
    private string? _publishedRelease;
    private UpdateProgress? _progress;
    private int _running;

    public UpdateCheck? LastCheck => Volatile.Read(ref _check);

    public string? NewerVersion => LastCheck?.Found?.Version ?? Volatile.Read(ref _publishedRelease);

    public UpdateProgress? Progress => Volatile.Read(ref _progress);

    public bool IsUpdating => Volatile.Read(ref _running) == 1;

    public void Record(UpdateCheck check) => Volatile.Write(ref _check, check);

    public void RecordRelease(string? version) => Volatile.Write(ref _publishedRelease, version);

    public void Report(UpdateProgress progress) => Volatile.Write(ref _progress, progress);

    public bool TryBegin() => Interlocked.CompareExchange(ref _running, 1, 0) == 0;

    public void End() => Interlocked.Exchange(ref _running, 0);
}
