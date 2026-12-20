namespace Vora.Application.Iptv;

public sealed class DvrStreamRuns
{
    public static readonly TimeSpan ShortRun = TimeSpan.FromSeconds(30);
    public const int ShortRunsInARowLimit = 5;

    private int _shortRunsInARow;

    public bool EverRanLong { get; private set; }

    public bool KeepsEnding => _shortRunsInARow >= ShortRunsInARowLimit;

    public bool HoldsOnlyARepeatedClip => KeepsEnding && !EverRanLong;

    public void Ended(TimeSpan lasted)
    {
        if (lasted < ShortRun)
        {
            _shortRunsInARow++;
            return;
        }

        _shortRunsInARow = 0;
        EverRanLong = true;
    }
}
