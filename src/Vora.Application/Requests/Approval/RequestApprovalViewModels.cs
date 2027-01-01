using Vora.Domain.Enums;

namespace Vora.Application.Requests.Approval;

public class ApprovalChoiceVM
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool RecommendedManual { get; set; }
    public string? Reason { get; set; }
}

public class RequestApprovalSettingsVM
{
    public RequestApprovalMode Mode { get; set; }
    public RequestApprovalRules Rules { get; set; } = RequestApprovalRules.Recommended();
    public RequestApprovalMode DefaultMode { get; set; } = RequestApprovalMode.Manual;
    public RequestApprovalMode RecommendedMode { get; set; } = RequestApprovalMode.Conditional;
    public RequestApprovalRules Recommended { get; set; } = RequestApprovalRules.Recommended();
    public Dictionary<string, string> RecommendedReasons { get; set; } = new();
    public List<ApprovalChoiceVM> SeriesTypes { get; set; } = new();
    public List<ApprovalChoiceVM> Genres { get; set; } = new();
    public List<ApprovalChoiceVM> Statuses { get; set; } = new();
}

public class SaveRequestApprovalSettingsRequest
{
    public RequestApprovalMode Mode { get; set; }
    public RequestApprovalRules Rules { get; set; } = RequestApprovalRules.Recommended();
}

public class AccountRequestApprovalVM
{
    public Guid UserId { get; set; }
    public AccountRequestApproval RequestApproval { get; set; }
    public RequestApprovalMode EffectiveMode { get; set; }
    public RequestApprovalMode ServerMode { get; set; }
    public RequestApprovalRules? CustomRules { get; set; }
}

public class SaveAccountRequestApprovalRequest
{
    public RequestApprovalRules? CustomRules { get; set; }
}

public class CheckRequestApprovalRequest
{
    public string ExternalId { get; set; } = string.Empty;
    public string Type { get; set; } = "TvShow";
    public string? ProviderId { get; set; }
    public Guid? UserId { get; set; }
}

public class RequestDecisionVM
{
    public RequestStatus RequestStatus { get; set; }
    public bool AutoApproved { get; set; }
    public List<string> Reasons { get; set; } = new();
    public List<string> Messages { get; set; } = new();
    public int? MissingEpisodes { get; set; }
    public int? MissingSeasons { get; set; }
    public RequestApprovalMode Mode { get; set; }
    public List<RequestApprovalCheckVM> Checks { get; set; } = new();
}

public class RequestApprovalCheckVM
{
    public string Rule { get; set; } = string.Empty;
    public string Found { get; set; } = string.Empty;
    public string Allowed { get; set; } = string.Empty;
    public ApprovalCheckOutcome Outcome { get; set; }
}

public class WatchlistRequestVM
{
    public RequestStatus RequestStatus { get; set; }
    public bool AutoApproved { get; set; }
    public bool CouldNotSend { get; set; }
}
