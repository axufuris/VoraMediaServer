namespace Vora.Application.Requests.Approval;

public static class RequestApprovalReasons
{
    public const string RequestsDisabled = "REQUESTS_DISABLED";
    public const string ManualApprovalMode = "MANUAL_APPROVAL_MODE";
    public const string MoviesRequireApproval = "MOVIES_REQUIRE_APPROVAL";
    public const string ShowsRequireApproval = "SHOWS_REQUIRE_APPROVAL";
    public const string EBooksRequireApproval = "EBOOKS_REQUIRE_APPROVAL";
    public const string AudiobooksRequireApproval = "AUDIOBOOKS_REQUIRE_APPROVAL";
    public const string ComicsRequireApproval = "COMICS_REQUIRE_APPROVAL";
    public const string WeeklyLimitReached = "WEEKLY_LIMIT_REACHED";
    public const string CouldNotSend = "COULD_NOT_SEND";
    public const string MetadataUnavailable = "METADATA_UNAVAILABLE";
    public const string MetadataIncomplete = "METADATA_INCOMPLETE";
    public const string MetadataInconsistent = "METADATA_INCONSISTENT";
    public const string SeriesTypeRequiresApproval = "SERIES_TYPE_REQUIRES_APPROVAL";
    public const string GenreRequiresApproval = "GENRE_REQUIRES_APPROVAL";
    public const string StatusRequiresApproval = "STATUS_REQUIRES_APPROVAL";
    public const string EpisodeLimitExceeded = "EPISODE_LIMIT_EXCEEDED";
    public const string SeasonLimitExceeded = "SEASON_LIMIT_EXCEEDED";
    public const string EpisodesPerSeasonLimitExceeded = "EPISODES_PER_SEASON_LIMIT_EXCEEDED";
}
