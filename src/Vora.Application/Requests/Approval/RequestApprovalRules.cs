using System.Text.Json;

namespace Vora.Application.Requests.Approval;

public sealed class ApprovalLimit
{
    public const int Smallest = 1;
    public const int Largest = 10000;

    public bool Enabled { get; set; }
    public int Value { get; set; }

    public ApprovalLimit() { }

    public ApprovalLimit(bool enabled, int value)
    {
        Enabled = enabled;
        Value = value;
    }

    public bool IsExceededBy(int count) => Enabled && count > Value;

    public ApprovalLimit Normalized(ApprovalLimit fallback) =>
        new(Enabled, Value is >= Smallest and <= Largest ? Value : fallback.Value);
}

public sealed class RequestApprovalRules
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public bool AutoApproveMovies { get; set; } = true;
    public bool AutoApproveShows { get; set; } = true;
    public bool AutoApproveEBooks { get; set; } = true;
    public bool AutoApproveAudiobooks { get; set; } = true;
    public bool AutoApproveComics { get; set; }
    public bool ApproveNextInSeries { get; set; } = true;
    public bool ApproveKnownAuthors { get; set; } = true;
    public bool ApproveKnownComics { get; set; } = true;
    public ApprovalLimit MaxReadingRequestsPerWeek { get; set; } = new(true, 10);
    public ApprovalLimit MaxMissingEpisodes { get; set; } = new(true, 100);
    public ApprovalLimit MaxMissingSeasons { get; set; } = new(true, 10);
    public ApprovalLimit MaxEpisodesPerSeason { get; set; } = new(true, 40);
    public bool IncludeSpecials { get; set; }
    public bool CountExistingEpisodes { get; set; }
    public bool CountQueuedEpisodes { get; set; }
    public bool RequireApprovalForIncompleteMetadata { get; set; } = true;
    public List<string> ManualSeriesTypes { get; set; } = RequestApprovalCatalog.RecommendedManualSeriesTypes();
    public List<int> ManualGenreIds { get; set; } = RequestApprovalCatalog.RecommendedManualGenreIds();
    public List<string> ManualStatuses { get; set; } = RequestApprovalCatalog.RecommendedManualStatuses();

    public bool SendsEvery(string readingType) => readingType switch
    {
        RequestTypes.EBook => AutoApproveEBooks,
        RequestTypes.Audiobook => AutoApproveAudiobooks,
        _ => AutoApproveComics
    };

    public static RequestApprovalRules Recommended() => new();

    public RequestApprovalRules Normalized()
    {
        var recommended = Recommended();
        return new RequestApprovalRules
        {
            AutoApproveMovies = AutoApproveMovies,
            AutoApproveShows = AutoApproveShows,
            AutoApproveEBooks = AutoApproveEBooks,
            AutoApproveAudiobooks = AutoApproveAudiobooks,
            AutoApproveComics = AutoApproveComics,
            ApproveNextInSeries = ApproveNextInSeries,
            ApproveKnownAuthors = ApproveKnownAuthors,
            ApproveKnownComics = ApproveKnownComics,
            MaxReadingRequestsPerWeek = (MaxReadingRequestsPerWeek ?? recommended.MaxReadingRequestsPerWeek).Normalized(recommended.MaxReadingRequestsPerWeek),
            MaxMissingEpisodes = (MaxMissingEpisodes ?? recommended.MaxMissingEpisodes).Normalized(recommended.MaxMissingEpisodes),
            MaxMissingSeasons = (MaxMissingSeasons ?? recommended.MaxMissingSeasons).Normalized(recommended.MaxMissingSeasons),
            MaxEpisodesPerSeason = (MaxEpisodesPerSeason ?? recommended.MaxEpisodesPerSeason).Normalized(recommended.MaxEpisodesPerSeason),
            IncludeSpecials = IncludeSpecials,
            CountExistingEpisodes = CountExistingEpisodes,
            CountQueuedEpisodes = CountQueuedEpisodes,
            RequireApprovalForIncompleteMetadata = RequireApprovalForIncompleteMetadata,
            ManualSeriesTypes = RequestApprovalCatalog.KnownSeriesTypes(ManualSeriesTypes ?? []),
            ManualGenreIds = RequestApprovalCatalog.KnownGenreIds(ManualGenreIds ?? []),
            ManualStatuses = RequestApprovalCatalog.KnownStatuses(ManualStatuses ?? [])
        };
    }

    public string ToJson() => JsonSerializer.Serialize(Normalized(), JsonOptions);

    public static RequestApprovalRules? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<RequestApprovalRules>(json, JsonOptions)?.Normalized();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static RequestApprovalRules FromJsonOrRecommended(string? json) => FromJson(json) ?? Recommended();
}
