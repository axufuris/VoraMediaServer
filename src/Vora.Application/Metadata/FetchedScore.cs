namespace Vora.Application.Metadata;

public sealed record FetchedScore(string Source, decimal? Value, bool WasAsked, bool IsSwitchedOff = false)
{
    public static FetchedScore Asked(string source, decimal? value) => new(source, value, true);

    public static FetchedScore NotAsked(string source) => new(source, null, false);

    public static FetchedScore SwitchedOff(string source) => new(source, null, false, true);

    public bool NeedsAskingAgain => !WasAsked && !IsSwitchedOff;
}
