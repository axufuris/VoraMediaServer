namespace Vora.Worker.SelfTest;

internal sealed record SelfTestTimings(TimeSpan Transcode, TimeSpan Settle)
{
    public static SelfTestTimings Default { get; } = new(TimeSpan.FromMinutes(2), TimeSpan.FromMilliseconds(500));
}
