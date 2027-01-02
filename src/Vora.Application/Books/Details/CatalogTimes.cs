namespace Vora.Application.Books.Details;

public enum CatalogLookupOutcome
{
    Done,
    NotInLibrary,
    NoMatch,
    Unavailable
}

public static class CatalogTimes
{
    public static readonly TimeSpan AskAgainAfter = TimeSpan.FromDays(30);
    public static readonly DateTime AskNow = DateTime.UnixEpoch;
    public static readonly TimeSpan WaitWithoutATime = TimeSpan.FromHours(1);
}
