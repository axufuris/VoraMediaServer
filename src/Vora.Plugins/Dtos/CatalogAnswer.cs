namespace Vora.Plugins.Dtos;

public enum CatalogStatus
{
    Found,
    NotFound,
    Unavailable
}

public enum CatalogProblem
{
    None,
    SwitchedOff,
    NotConfigured,
    CredentialsRefused,
    RateLimited,
    DailyLimit,
    Unreachable
}

public sealed class CatalogAnswer<T> where T : class
{
    public CatalogStatus Status { get; private init; }
    public CatalogProblem Problem { get; private init; }
    public DateTime? RetryAtUtc { get; private init; }
    public bool IsOneFailure => Status == CatalogStatus.Unavailable && Problem == CatalogProblem.Unreachable && RetryAtUtc == null;
    public T? Value { get; private init; }

    public static CatalogAnswer<T> Found(T value) => new() { Status = CatalogStatus.Found, Value = value };
    public static CatalogAnswer<T> NotFound() => new() { Status = CatalogStatus.NotFound };
    public static CatalogAnswer<T> Unavailable(CatalogProblem problem, DateTime? retryAtUtc = null) =>
        new() { Status = CatalogStatus.Unavailable, Problem = problem, RetryAtUtc = retryAtUtc };
}

public sealed record CatalogCredit(string Text, string Url);
