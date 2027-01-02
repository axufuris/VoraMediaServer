namespace Vora.Application.Downloads.Copies;

public sealed class OfflineCopyProgress
{
    private volatile Running? _running;

    public void Report(Guid copyId, double fraction) => _running = new Running(copyId, Math.Clamp(fraction, 0, 1));

    public void Clear() => _running = null;

    public double? Of(Guid copyId) => _running is { } running && running.CopyId == copyId ? running.Fraction : null;

    private sealed record Running(Guid CopyId, double Fraction);
}
