namespace Vora.Application.Libraries;

public static class LinkedVideoSettings
{
    public static bool ExcludesAny(bool findExtras, bool onlyShowTrailers) =>
        !findExtras || onlyShowTrailers;

    public static bool Widens(bool findExtrasBefore, bool onlyShowTrailersBefore, bool findExtras, bool onlyShowTrailers) =>
        findExtras && (!findExtrasBefore || (onlyShowTrailersBefore && !onlyShowTrailers));
}
