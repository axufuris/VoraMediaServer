namespace Vora.Domain.Enums;

public static class MarkerSources
{
    public static bool LooksOnline(MarkerSource source) =>
        source is MarkerSource.OnlinePreferred or MarkerSource.OnlineOnly;

    public static bool DetectsOnServer(MarkerSource source) =>
        source is MarkerSource.ServerDetection or MarkerSource.OnlinePreferred;
}
