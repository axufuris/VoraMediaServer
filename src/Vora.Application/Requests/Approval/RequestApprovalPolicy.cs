using Vora.Domain.Enums;
using Vora.Plugins.Dtos;

namespace Vora.Application.Requests.Approval;

public sealed record RequestedTitle(bool IsShow, SeriesFactsDto? Facts, IReadOnlyList<SeasonHoldingDto> Holdings)
{
    public static RequestedTitle Movie() => new(false, null, []);
    public static RequestedTitle Show(SeriesFactsDto? facts, IReadOnlyList<SeasonHoldingDto>? holdings = null) => new(true, facts, holdings ?? []);
}

public sealed class RequestApprovalDecision
{
    public bool Approve => Reasons.Count == 0;
    public List<string> Reasons { get; } = new();
    public List<string> Messages { get; } = new();
    public int? MissingEpisodes { get; set; }
    public int? MissingSeasons { get; set; }

    public void Hold(string reason, string message)
    {
        if (Reasons.Contains(reason)) return;
        Reasons.Add(reason);
        Messages.Add(message);
    }
}

public static class RequestApprovalPolicy
{
    public static RequestApprovalDecision Decide(RequestApprovalMode mode, RequestApprovalRules rules, RequestedTitle title)
    {
        var decision = new RequestApprovalDecision();
        var size = title.IsShow && title.Facts is not null ? SeriesSize.Of(title.Facts, title.Holdings, rules) : null;
        decision.MissingEpisodes = size?.MissingEpisodes;
        decision.MissingSeasons = size?.MissingSeasons;

        switch (mode)
        {
            case RequestApprovalMode.Automatic:
                return decision;
            case RequestApprovalMode.Manual:
            case RequestApprovalMode.Disabled:
                decision.Hold(RequestApprovalReasons.ManualApprovalMode, "Every request on this account waits for an administrator.");
                return decision;
        }

        if (!title.IsShow)
        {
            if (!rules.AutoApproveMovies) decision.Hold(RequestApprovalReasons.MoviesRequireApproval, "Movie requests wait for an administrator.");
            return decision;
        }

        if (!rules.AutoApproveShows) decision.Hold(RequestApprovalReasons.ShowsRequireApproval, "TV requests wait for an administrator.");

        if (title.Facts is null)
        {
            if (rules.RequireApprovalForIncompleteMetadata)
                decision.Hold(RequestApprovalReasons.MetadataUnavailable, "TMDB details for this show couldn't be read, so its size is unknown.");
            return decision;
        }

        CheckMetadata(decision, rules, title.Facts);
        CheckSeriesType(decision, rules, title.Facts);
        CheckGenres(decision, rules, title.Facts);
        CheckStatus(decision, rules, title.Facts);
        if (size is not null) CheckLimits(decision, rules, size);
        return decision;
    }

    private static void CheckMetadata(RequestApprovalDecision decision, RequestApprovalRules rules, SeriesFactsDto facts)
    {
        if (!rules.RequireApprovalForIncompleteMetadata) return;

        var missing = MetadataCheck.MissingFields(facts, rules.IncludeSpecials);
        if (missing.Count > 0)
            decision.Hold(RequestApprovalReasons.MetadataIncomplete, $"TMDB has no {string.Join(", ", missing)} for this show.");

        var inconsistency = MetadataCheck.Inconsistency(facts);
        if (inconsistency is not null)
            decision.Hold(RequestApprovalReasons.MetadataInconsistent, inconsistency);
    }

    private static void CheckSeriesType(RequestApprovalDecision decision, RequestApprovalRules rules, SeriesFactsDto facts)
    {
        var key = RequestApprovalCatalog.SeriesTypeKey(facts.SeriesType);
        if (!rules.ManualSeriesTypes.Contains(key)) return;

        var message = string.IsNullOrWhiteSpace(facts.SeriesType)
            ? "TMDB gives no show type, which needs approval."
            : $"Show type {facts.SeriesType.Trim()} needs approval.";
        decision.Hold(RequestApprovalReasons.SeriesTypeRequiresApproval, message);
    }

    private static void CheckGenres(RequestApprovalDecision decision, RequestApprovalRules rules, SeriesFactsDto facts)
    {
        var held = facts.Genres.Where(g => rules.ManualGenreIds.Contains(g.Id)).Select(GenreName).Distinct().ToList();
        if (held.Count == 0) return;

        var noun = held.Count == 1 ? "Genre" : "Genres";
        var verb = held.Count == 1 ? "needs" : "need";
        decision.Hold(RequestApprovalReasons.GenreRequiresApproval, $"{noun} {string.Join(", ", held)} {verb} approval.");
    }

    private static string GenreName(SeriesGenreDto genre) =>
        RequestApprovalCatalog.Genres.FirstOrDefault(g => g.Value == genre.Id)?.Label ?? genre.Name;

    private static void CheckStatus(RequestApprovalDecision decision, RequestApprovalRules rules, SeriesFactsDto facts)
    {
        var key = RequestApprovalCatalog.StatusKey(facts.Status);
        if (key is null || !rules.ManualStatuses.Contains(key)) return;
        decision.Hold(RequestApprovalReasons.StatusRequiresApproval, $"Shows with the status {key} need approval.");
    }

    private static void CheckLimits(RequestApprovalDecision decision, RequestApprovalRules rules, SeriesSize size)
    {
        if (rules.MaxMissingEpisodes.IsExceededBy(size.MissingEpisodes))
            decision.Hold(RequestApprovalReasons.EpisodeLimitExceeded,
                $"{size.MissingEpisodes} missing episodes is more than the limit of {rules.MaxMissingEpisodes.Value}.");

        if (rules.MaxMissingSeasons.IsExceededBy(size.MissingSeasons))
            decision.Hold(RequestApprovalReasons.SeasonLimitExceeded,
                $"{size.MissingSeasons} missing seasons is more than the limit of {rules.MaxMissingSeasons.Value}.");

        if (rules.MaxEpisodesPerSeason.IsExceededBy(size.LargestSeasonEpisodes))
            decision.Hold(RequestApprovalReasons.EpisodesPerSeasonLimitExceeded,
                $"Season {size.LargestSeasonNumber} has {size.LargestSeasonEpisodes} episodes, more than the limit of {rules.MaxEpisodesPerSeason.Value} a season.");
    }
}

public sealed record SeriesSize(int MissingEpisodes, int MissingSeasons, int LargestSeasonNumber, int LargestSeasonEpisodes)
{
    public static SeriesSize Of(SeriesFactsDto facts, IReadOnlyList<SeasonHoldingDto> holdings, RequestApprovalRules rules)
    {
        var missingEpisodes = 0;
        var missingSeasons = 0;
        var largestNumber = 0;
        var largestCount = 0;

        foreach (var season in CountedSeasons(facts, rules.IncludeSpecials))
        {
            var episodes = Math.Max(0, season.EpisodeCount ?? 0);
            var holding = holdings.FirstOrDefault(h => h.SeasonNumber == season.SeasonNumber);
            var held = (rules.CountExistingEpisodes ? 0 : holding?.DownloadedEpisodes ?? 0)
                     + (rules.CountQueuedEpisodes ? 0 : holding?.QueuedEpisodes ?? 0);
            var missing = Math.Max(0, episodes - held);

            missingEpisodes += missing;
            if (missing > 0) missingSeasons++;
            if (episodes > largestCount)
            {
                largestCount = episodes;
                largestNumber = season.SeasonNumber;
            }
        }

        return new SeriesSize(missingEpisodes, missingSeasons, largestNumber, largestCount);
    }

    public static IEnumerable<SeriesSeasonDto> CountedSeasons(SeriesFactsDto facts, bool includeSpecials) =>
        facts.Seasons.Where(s => s.SeasonNumber > 0 || (includeSpecials && s.SeasonNumber == 0));
}

public static class MetadataCheck
{
    public static List<string> MissingFields(SeriesFactsDto facts, bool includeSpecials)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(facts.SeriesType)) missing.Add("show type");
        if (string.IsNullOrWhiteSpace(facts.Status)) missing.Add("status");
        if (facts.Genres.Count == 0) missing.Add("genres");

        var seasons = SeriesSize.CountedSeasons(facts, includeSpecials).ToList();
        if (seasons.Count == 0) missing.Add("seasons");
        else if (seasons.Any(s => s.EpisodeCount is null)) missing.Add("episode counts");
        return missing;
    }

    public static string? Inconsistency(SeriesFactsDto facts)
    {
        var regular = facts.Seasons.Where(s => s.SeasonNumber > 0).ToList();
        if (regular.Count == 0) return null;

        if (facts.NumberOfSeasons is int seasons && seasons != regular.Count)
            return $"TMDB lists {regular.Count} seasons but says the show has {seasons}.";

        return null;
    }
}
