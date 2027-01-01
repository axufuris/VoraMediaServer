using Vora.Domain.Enums;
using Vora.Plugins.Dtos;

namespace Vora.Application.Requests.Approval;

public sealed record RequestedTitle(bool IsShow, SeriesFactsDto? Facts, IReadOnlyList<SeasonHoldingDto> Holdings)
{
    public string Type { get; private init; } = "Movie";
    public ReadingFacts? Reading { get; private init; }

    public static RequestedTitle Movie() => new(false, null, []);
    public static RequestedTitle Of(string type, ReadingFacts? reading = null) => new(false, null, []) { Type = RequestTypes.Canonical(type), Reading = reading };
    public static RequestedTitle Show(SeriesFactsDto? facts, IReadOnlyList<SeasonHoldingDto>? holdings = null) => new(true, facts, holdings ?? []);
}

public enum ApprovalCheckOutcome
{
    Passed,
    Failed,
    Off
}

public sealed record RequestApprovalCheck(string Rule, string Found, string Allowed, ApprovalCheckOutcome Outcome);

public sealed class RequestApprovalDecision
{
    public bool Approve => Reasons.Count == 0;
    public List<string> Reasons { get; } = new();
    public List<string> Messages { get; } = new();
    public List<RequestApprovalCheck> Checks { get; } = new();
    public int? MissingEpisodes { get; set; }
    public int? MissingSeasons { get; set; }

    public void Hold(string reason, string message)
    {
        if (Reasons.Contains(reason)) return;
        Reasons.Add(reason);
        Messages.Add(message);
    }

    public void Pass(string rule, string found, string allowed) =>
        Checks.Add(new RequestApprovalCheck(rule, found, allowed, ApprovalCheckOutcome.Passed));

    public void Off(string rule, string found, string allowed) =>
        Checks.Add(new RequestApprovalCheck(rule, found, allowed, ApprovalCheckOutcome.Off));

    public void Fail(string rule, string found, string allowed, string reason, string message)
    {
        Checks.Add(new RequestApprovalCheck(rule, found, allowed, ApprovalCheckOutcome.Failed));
        Hold(reason, message);
    }
}

public static class RequestApprovalPolicy
{
    private const string ApprovalModeRule = "Approval mode";
    private const string MetadataRule = "TMDB details";

    public static RequestApprovalDecision Decide(RequestApprovalMode mode, RequestApprovalRules rules, RequestedTitle title)
    {
        var decision = new RequestApprovalDecision();
        var size = title.IsShow && title.Facts is not null ? SeriesSize.Of(title.Facts, title.Holdings, rules) : null;
        decision.MissingEpisodes = size?.MissingEpisodes;
        decision.MissingSeasons = size?.MissingSeasons;

        switch (mode)
        {
            case RequestApprovalMode.Automatic:
                decision.Pass(ApprovalModeRule, "Automatic", "Every request is sent");
                return decision;
            case RequestApprovalMode.Manual:
            case RequestApprovalMode.Disabled:
                decision.Fail(ApprovalModeRule, mode.ToString(), "Only Conditional or Automatic send requests",
                    RequestApprovalReasons.ManualApprovalMode, "Every request on this account waits for an administrator.");
                return decision;
        }

        decision.Pass(ApprovalModeRule, "Conditional", "Requests that pass every rule are sent");

        if (RequestTypes.IsReading(title.Type))
        {
            CheckReading(decision, rules, title.Type, title.Reading);
            return decision;
        }

        if (!title.IsShow)
        {
            if (rules.AutoApproveMovies) decision.Pass("Movies", "A movie", "Sent automatically");
            else decision.Fail("Movies", "A movie", "Wait for approval", RequestApprovalReasons.MoviesRequireApproval, "Movie requests wait for an administrator.");
            return decision;
        }

        if (rules.AutoApproveShows) decision.Pass("TV shows", "A TV show", "Sent automatically");
        else decision.Fail("TV shows", "A TV show", "Wait for approval", RequestApprovalReasons.ShowsRequireApproval, "TV requests wait for an administrator.");

        if (title.Facts is null)
        {
            if (rules.RequireApprovalForIncompleteMetadata)
                decision.Fail(MetadataRule, "Couldn't be read", "Required",
                    RequestApprovalReasons.MetadataUnavailable, "TMDB details for this show couldn't be read, so its size is unknown.");
            else decision.Off(MetadataRule, "Couldn't be read", "Not required");
            return decision;
        }

        CheckMetadata(decision, rules, title.Facts);
        CheckSeriesType(decision, rules, title.Facts);
        CheckGenres(decision, rules, title.Facts);
        CheckStatus(decision, rules, title.Facts);
        if (size is not null) CheckLimits(decision, rules, size);
        return decision;
    }

    private static void CheckReading(RequestApprovalDecision decision, RequestApprovalRules rules, string type, ReadingFacts? facts)
    {
        var (rule, found, reason, message) = type switch
        {
            RequestTypes.EBook => ("E-books", "An e-book", RequestApprovalReasons.EBooksRequireApproval, "E-book requests wait for an administrator."),
            RequestTypes.Audiobook => ("Audiobooks", "An audiobook", RequestApprovalReasons.AudiobooksRequireApproval, "Audiobook requests wait for an administrator."),
            _ => ("Comics", "A comic", RequestApprovalReasons.ComicsRequireApproval, "Comic requests wait for an administrator.")
        };
        if (rules.SendsEvery(type)) decision.Pass(rule, found, "Sent automatically");
        else if (facts?.SeriesBeingRead is { } series) decision.Pass("Series being read", series, "Its next book is sent automatically");
        else if (facts?.AuthorOnShelf is { } author) decision.Pass("Author in the library", author, "Sent automatically");
        else if (facts?.ComicOnShelf is { } comic) decision.Pass("Comic in the library", comic, "Sent automatically");
        else decision.Fail(rule, found, "Wait for approval", reason, message);

        if (facts == null) return;
        CheckLimit(decision, "Books and comics in a week", rules.MaxReadingRequestsPerWeek, facts.RequestsThisWeek,
            facts.RequestsThisWeek.ToString(System.Globalization.CultureInfo.InvariantCulture), RequestApprovalReasons.WeeklyLimitReached,
            $"This account has asked for more than {rules.MaxReadingRequestsPerWeek.Value} books and comics in 7 days.");
    }

    private static void CheckMetadata(RequestApprovalDecision decision, RequestApprovalRules rules, SeriesFactsDto facts)
    {
        var missing = MetadataCheck.MissingFields(facts, rules.IncludeSpecials);
        var inconsistency = MetadataCheck.Inconsistency(facts);
        var found = missing.Count > 0 ? $"Missing {string.Join(", ", missing)}"
            : inconsistency is not null ? "Season count disagrees"
            : "Complete";

        if (!rules.RequireApprovalForIncompleteMetadata)
        {
            decision.Off(MetadataRule, found, "Not checked");
            return;
        }

        if (missing.Count == 0 && inconsistency is null)
        {
            decision.Pass(MetadataRule, found, "Complete and consistent");
            return;
        }

        if (missing.Count > 0)
            decision.Fail(MetadataRule, found, "Complete and consistent",
                RequestApprovalReasons.MetadataIncomplete, $"TMDB has no {string.Join(", ", missing)} for this show.");

        if (inconsistency is not null)
            decision.Fail("Season count", inconsistency, "TMDB's count matches its seasons",
                RequestApprovalReasons.MetadataInconsistent, inconsistency);
    }

    private static void CheckSeriesType(RequestApprovalDecision decision, RequestApprovalRules rules, SeriesFactsDto facts)
    {
        var key = RequestApprovalCatalog.SeriesTypeKey(facts.SeriesType);
        var found = string.IsNullOrWhiteSpace(facts.SeriesType) ? "None given" : facts.SeriesType.Trim();
        var allowed = NeedApproval(rules.ManualSeriesTypes);

        if (!rules.ManualSeriesTypes.Contains(key))
        {
            decision.Pass("Show type", found, allowed);
            return;
        }

        var message = string.IsNullOrWhiteSpace(facts.SeriesType)
            ? "TMDB gives no show type, which needs approval."
            : $"Show type {facts.SeriesType.Trim()} needs approval.";
        decision.Fail("Show type", found, allowed, RequestApprovalReasons.SeriesTypeRequiresApproval, message);
    }

    private static void CheckGenres(RequestApprovalDecision decision, RequestApprovalRules rules, SeriesFactsDto facts)
    {
        var found = facts.Genres.Count == 0 ? "None given" : string.Join(", ", facts.Genres.Select(GenreName).Distinct());
        var allowed = NeedApproval(rules.ManualGenreIds.Select(GenreLabel));
        var held = facts.Genres.Where(g => rules.ManualGenreIds.Contains(g.Id)).Select(GenreName).Distinct().ToList();
        if (held.Count == 0)
        {
            decision.Pass("Genres", found, allowed);
            return;
        }

        var noun = held.Count == 1 ? "Genre" : "Genres";
        var verb = held.Count == 1 ? "needs" : "need";
        decision.Fail("Genres", found, allowed, RequestApprovalReasons.GenreRequiresApproval, $"{noun} {string.Join(", ", held)} {verb} approval.");
    }

    private static string GenreName(SeriesGenreDto genre) =>
        RequestApprovalCatalog.Genres.FirstOrDefault(g => g.Value == genre.Id)?.Label ?? genre.Name;

    private static string GenreLabel(int id) =>
        RequestApprovalCatalog.Genres.FirstOrDefault(g => g.Value == id)?.Label ?? id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string NeedApproval(IEnumerable<string> held)
    {
        var list = held.ToList();
        return list.Count == 0 ? "None need approval" : $"Needs approval: {string.Join(", ", list)}";
    }

    private static void CheckStatus(RequestApprovalDecision decision, RequestApprovalRules rules, SeriesFactsDto facts)
    {
        var key = RequestApprovalCatalog.StatusKey(facts.Status);
        var found = string.IsNullOrWhiteSpace(facts.Status) ? "None given" : facts.Status.Trim();
        var allowed = NeedApproval(rules.ManualStatuses);

        if (key is null || !rules.ManualStatuses.Contains(key))
        {
            decision.Pass("Status", found, allowed);
            return;
        }

        decision.Fail("Status", found, allowed, RequestApprovalReasons.StatusRequiresApproval, $"Shows with the status {key} need approval.");
    }

    private static void CheckLimits(RequestApprovalDecision decision, RequestApprovalRules rules, SeriesSize size)
    {
        CheckLimit(decision, "Missing episodes", rules.MaxMissingEpisodes, size.MissingEpisodes, size.MissingEpisodes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            RequestApprovalReasons.EpisodeLimitExceeded,
            $"{size.MissingEpisodes} missing episodes is more than the limit of {rules.MaxMissingEpisodes.Value}.");

        CheckLimit(decision, "Missing seasons", rules.MaxMissingSeasons, size.MissingSeasons, size.MissingSeasons.ToString(System.Globalization.CultureInfo.InvariantCulture),
            RequestApprovalReasons.SeasonLimitExceeded,
            $"{size.MissingSeasons} missing seasons is more than the limit of {rules.MaxMissingSeasons.Value}.");

        var largest = size.LargestSeasonEpisodes == 0 ? "0" : $"{size.LargestSeasonEpisodes} (season {size.LargestSeasonNumber})";
        CheckLimit(decision, "Episodes in a season", rules.MaxEpisodesPerSeason, size.LargestSeasonEpisodes, largest,
            RequestApprovalReasons.EpisodesPerSeasonLimitExceeded,
            $"Season {size.LargestSeasonNumber} has {size.LargestSeasonEpisodes} episodes, more than the limit of {rules.MaxEpisodesPerSeason.Value} a season.");
    }

    private static void CheckLimit(RequestApprovalDecision decision, string rule, ApprovalLimit limit, int count, string found, string reason, string message)
    {
        if (!limit.Enabled)
        {
            decision.Off(rule, found, "No limit");
            return;
        }

        var allowed = $"At most {limit.Value}";
        if (limit.IsExceededBy(count)) decision.Fail(rule, found, allowed, reason, message);
        else decision.Pass(rule, found, allowed);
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
