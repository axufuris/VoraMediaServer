namespace Vora.Application.Media.Dtos;

public sealed record StoredSeasonRatings(
    Guid SeasonId,
    decimal? Score,
    bool ShowIsUnmatched,
    bool HasTmdbId,
    bool Rating1Locked,
    bool Rating2Locked,
    decimal? Rating1,
    string? Name1,
    decimal? Rating2,
    string? Name2);
