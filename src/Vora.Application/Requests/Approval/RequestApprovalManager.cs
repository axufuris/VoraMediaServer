using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Requests.Approval;

public sealed record ApprovalPolicyChoice(RequestApprovalMode Mode, RequestApprovalRules Rules);

public interface IRequestApprovalManager
{
    Task<RequestApprovalSettingsVM> GetSettingsAsync();
    Task<RequestApprovalSettingsVM> SaveSettingsAsync(SaveRequestApprovalSettingsRequest request);
    Task<AccountRequestApprovalVM?> GetAccountAsync(Guid userId);
    Task<AccountRequestApprovalVM?> SaveAccountAsync(Guid userId, SaveAccountRequestApprovalRequest request);
    Task<ApprovalPolicyChoice> ForAccountAsync(User user);
    Task<RequestApprovalDecision> DecideAsync(ApprovalPolicyChoice policy, string externalId, string providerId, string type, Guid? userId = null, Guid? profileId = null, CancellationToken cancellationToken = default);
    Task<RequestDecisionVM?> CheckAsync(CheckRequestApprovalRequest request, CancellationToken cancellationToken = default);
}

public sealed class RequestApprovalManager(
    ISystemSettingsRepository settingsRepository,
    IUserRepository userRepository,
    IRequestRepository requestRepository,
    IReadingApprovalFacts readingFacts,
    IServiceProvider serviceProvider,
    ILogger<RequestApprovalManager> logger) : IRequestApprovalManager
{
    public static readonly IReadOnlyDictionary<string, string> RecommendedReasons = new Dictionary<string, string>
    {
        ["mode"] = "Everyday requests go straight through; unusual ones wait for you.",
        ["autoApproveMovies"] = "A movie is one download, so it's safe to send at once.",
        ["autoApproveShows"] = "Most shows are a sensible size; the limits below catch the rest.",
        ["maxMissingEpisodes"] = "Around 100 episodes covers most finished dramas without filling a disk.",
        ["maxMissingSeasons"] = "Ten seasons lets long favourites through but stops decades-long runs.",
        ["autoApproveEBooks"] = "An e-book is one small file.",
        ["autoApproveAudiobooks"] = "An audiobook is one title, about the size of a movie at most.",
        ["autoApproveComics"] = "Asking for a comic series can fetch hundreds of issues.",
        ["approveNextInSeries"] = "The next book of a series someone is reading is a safe bet.",
        ["approveKnownAuthors"] = "You already keep books by this author.",
        ["approveKnownComics"] = "You already keep this comic, so more of it is no surprise.",
        ["maxReadingRequestsPerWeek"] = "Ten a week is plenty for most readers, and stops a whole shelf being asked for at once.",
        ["maxEpisodesPerSeason"] = "Drama seasons rarely pass 40 episodes; daily shows do.",
        ["includeSpecials"] = "Specials are often extras, so they shouldn't push a show over a limit.",
        ["countExistingEpisodes"] = "Episodes you already have won't be downloaded again.",
        ["countQueuedEpisodes"] = "Episodes Sonarr is already fetching don't add to the request.",
        ["requireApprovalForIncompleteMetadata"] = "If TMDB can't say how big a show is, check it yourself.",
        ["seriesTypes"] = "News, talk shows and clips run without end; drama and documentaries don't.",
        ["genres"] = "News, soaps and talk shows have the most episodes by far.",
        ["statuses"] = "A show's status says little about its size, so none need approval."
    };

    public async Task<RequestApprovalSettingsVM> GetSettingsAsync()
    {
        var settings = await settingsRepository.GetSettingsAsync();
        return SettingsView(settings.RequestApprovalMode, RequestApprovalRules.FromJsonOrRecommended(settings.RequestApprovalRules));
    }

    public async Task<RequestApprovalSettingsVM> SaveSettingsAsync(SaveRequestApprovalSettingsRequest request)
    {
        if (!Enum.IsDefined(request.Mode)) throw new ArgumentException("That approval mode doesn't exist.");

        var rules = (request.Rules ?? RequestApprovalRules.Recommended()).Normalized();
        var settings = await settingsRepository.GetSettingsForUpdateAsync();
        settings.RequestApprovalMode = request.Mode;
        settings.RequestApprovalRules = rules.ToJson();
        await settingsRepository.SaveChangesAsync();
        return SettingsView(request.Mode, rules);
    }

    public async Task<AccountRequestApprovalVM?> GetAccountAsync(Guid userId)
    {
        var user = await userRepository.GetUserByIdAsync(userId);
        if (user is null) return null;

        var settings = await settingsRepository.GetSettingsAsync();
        return AccountView(user, settings.RequestApprovalMode);
    }

    public async Task<AccountRequestApprovalVM?> SaveAccountAsync(Guid userId, SaveAccountRequestApprovalRequest request)
    {
        var user = await userRepository.GetUserByIdAsync(userId);
        if (user is null) return null;

        user.RequestApprovalRules = request.CustomRules?.Normalized().ToJson();
        await userRepository.UpdateUserAsync(user);

        var settings = await settingsRepository.GetSettingsAsync();
        return AccountView(user, settings.RequestApprovalMode);
    }

    public async Task<ApprovalPolicyChoice> ForAccountAsync(User user)
    {
        var settings = await settingsRepository.GetSettingsAsync();
        var rules = RequestApprovalRules.FromJson(user.RequestApprovalRules)
            ?? RequestApprovalRules.FromJsonOrRecommended(settings.RequestApprovalRules);
        return new ApprovalPolicyChoice(EffectiveMode(user.RequestApproval, settings.RequestApprovalMode), rules);
    }

    public static RequestApprovalMode EffectiveMode(AccountRequestApproval account, RequestApprovalMode server) => server == RequestApprovalMode.Disabled
        ? RequestApprovalMode.Disabled
        : account switch
        {
            AccountRequestApproval.Manual => RequestApprovalMode.Manual,
            AccountRequestApproval.Automatic => RequestApprovalMode.Automatic,
            AccountRequestApproval.Conditional => RequestApprovalMode.Conditional,
            _ => server
        };

    public async Task<RequestApprovalDecision> DecideAsync(ApprovalPolicyChoice policy, string externalId, string providerId, string type, Guid? userId = null, Guid? profileId = null, CancellationToken cancellationToken = default)
    {
        if (RequestTypes.IsReading(type))
        {
            var canonical = RequestTypes.Canonical(type);
            var facts = policy.Mode == RequestApprovalMode.Conditional
                ? await readingFacts.GatherAsync(policy.Rules, new ReadingAsk(externalId, canonical, userId, profileId), cancellationToken)
                : null;
            return RequestApprovalPolicy.Decide(policy.Mode, policy.Rules, RequestedTitle.Of(canonical, facts));
        }

        var isShow = type.Equals("TvShow", StringComparison.OrdinalIgnoreCase);
        if (!isShow || policy.Mode is RequestApprovalMode.Automatic or RequestApprovalMode.Disabled)
            return RequestApprovalPolicy.Decide(policy.Mode, policy.Rules, isShow ? RequestedTitle.Show(null) : RequestedTitle.Of(type));

        var seriesFacts = await SeriesFactsAsync(externalId, providerId, cancellationToken);
        var holdings = seriesFacts is null ? [] : await SeasonHoldingsAsync(externalId, cancellationToken);
        return RequestApprovalPolicy.Decide(policy.Mode, policy.Rules, RequestedTitle.Show(seriesFacts, holdings));
    }

    public async Task<RequestDecisionVM?> CheckAsync(CheckRequestApprovalRequest request, CancellationToken cancellationToken = default)
    {
        ApprovalPolicyChoice policy;
        if (request.UserId is Guid userId)
        {
            var user = await userRepository.GetUserByIdAsync(userId);
            if (user is null) return null;
            policy = await ForAccountAsync(user);
            if (!user.CanRequestMedia) policy = policy with { Mode = RequestApprovalMode.Disabled };
        }
        else
        {
            var settings = await settingsRepository.GetSettingsAsync();
            policy = new ApprovalPolicyChoice(settings.RequestApprovalMode, RequestApprovalRules.FromJsonOrRecommended(settings.RequestApprovalRules));
        }

        if (policy.Mode == RequestApprovalMode.Disabled)
        {
            return new RequestDecisionVM
            {
                Mode = policy.Mode,
                RequestStatus = RequestStatus.Denied,
                Reasons = [RequestApprovalReasons.RequestsDisabled],
                Messages = ["Requests are turned off, so this title would only be added to the watchlist."]
            };
        }

        var decision = await DecideAsync(policy, request.ExternalId, request.ProviderId ?? string.Empty, request.Type, request.UserId, cancellationToken: cancellationToken);
        return DecisionView(policy.Mode, decision);
    }

    public static RequestDecisionVM DecisionView(RequestApprovalMode mode, RequestApprovalDecision decision) => new()
    {
        Mode = mode,
        RequestStatus = decision.Approve ? RequestStatus.Approved : RequestStatus.Pending,
        AutoApproved = decision.Approve,
        Reasons = decision.Reasons.ToList(),
        Messages = decision.Messages.ToList(),
        MissingEpisodes = decision.MissingEpisodes,
        MissingSeasons = decision.MissingSeasons,
        Checks = decision.Checks
            .Select(c => new RequestApprovalCheckVM { Rule = c.Rule, Found = c.Found, Allowed = c.Allowed, Outcome = c.Outcome })
            .ToList()
    };

    private async Task<SeriesFactsDto?> SeriesFactsAsync(string externalId, string providerId, CancellationToken cancellationToken)
    {
        var providers = serviceProvider.GetServices<IVoraPlugin>().OfType<IDiscoveryProvider>()
            .OrderByDescending(p => p.Id.Equals(providerId, StringComparison.OrdinalIgnoreCase));

        foreach (var provider in providers)
        {
            try
            {
                var facts = await provider.GetSeriesFactsAsync(externalId, cancellationToken);
                if (facts is not null) return facts;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Couldn't read the details of show {ExternalId} from {Provider} for request approval.", externalId, provider.Name);
            }
        }
        return null;
    }

    private async Task<IReadOnlyList<SeasonHoldingDto>> SeasonHoldingsAsync(string externalId, CancellationToken cancellationToken)
    {
        var plugins = serviceProvider.GetServices<IVoraPlugin>().OfType<IRequestProvider>().ToList();
        var servers = (await requestRepository.GetAllServersAsync())
            .Where(s => s.IsEnabled && s.MediaType.Equals("TvShow", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.IsDefault);

        foreach (var server in servers)
        {
            var plugin = plugins.FirstOrDefault(p => p.Id == server.ProviderId);
            if (plugin is null) continue;

            try
            {
                var holdings = await plugin.GetSeasonHoldingsAsync(externalId, server.Hostname, server.Port, server.UseSsl, server.UrlBase, server.ApiKey, cancellationToken);
                if (holdings is not null) return holdings;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Couldn't ask {Server} which episodes of show {ExternalId} it already has.", server.Name, externalId);
            }
        }
        return [];
    }

    private static AccountRequestApprovalVM AccountView(User user, RequestApprovalMode serverMode) => new()
    {
        UserId = user.Id,
        RequestApproval = user.RequestApproval,
        ServerMode = serverMode,
        EffectiveMode = user.CanRequestMedia ? EffectiveMode(user.RequestApproval, serverMode) : RequestApprovalMode.Disabled,
        CustomRules = RequestApprovalRules.FromJson(user.RequestApprovalRules)
    };

    private static RequestApprovalSettingsVM SettingsView(RequestApprovalMode mode, RequestApprovalRules rules) => new()
    {
        Mode = mode,
        Rules = rules,
        DefaultMode = ServerSetting.DefaultRequestApprovalMode,
        RecommendedMode = RequestApprovalMode.Conditional,
        Recommended = RequestApprovalRules.Recommended(),
        RecommendedReasons = new Dictionary<string, string>(RecommendedReasons),
        SeriesTypes = RequestApprovalCatalog.SeriesTypes.Select(c => Choice(c.Value, c)).ToList(),
        Genres = RequestApprovalCatalog.Genres.Select(c => Choice(c.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), c)).ToList(),
        Statuses = RequestApprovalCatalog.Statuses.Select(c => Choice(c.Value, c)).ToList()
    };

    private static ApprovalChoiceVM Choice<T>(string key, ApprovalChoice<T> choice) => new()
    {
        Key = key,
        Label = choice.Label,
        RecommendedManual = choice.RecommendedManual,
        Reason = choice.Reason
    };
}
