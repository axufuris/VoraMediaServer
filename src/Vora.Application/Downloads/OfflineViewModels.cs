using Vora.Application.Users.AccessHours;
using Vora.Domain.Enums;

namespace Vora.Application.Downloads;

public enum OfflineKind
{
    Media,
    PodcastEpisode,
    Recording
}

public enum OfflineItemState
{
    Ok,
    NotAllowed,
    Gone,
    Newer
}

public enum OfflineStatus
{
    Ready,
    Preparing,
    NotPossible,
    NotFound,
    Choices
}

public enum OfflineFileRole
{
    Package,
    Audio,
    Video,
    Subtitle,
    Cover,
    Backdrop
}

public enum OfflineAction
{
    Place,
    Finished,
    Unfinished,
    Played,
    Bookmark,
    Annotation
}

public enum OfflineEntryState
{
    Saved,
    Older,
    NotFound,
    Invalid
}

public class OfflineCheckRequest
{
    public string? DeviceKey { get; set; }
    public List<OfflineCheckItem> Items { get; set; } = [];
}

public class OfflineCheckItem
{
    public OfflineKind Kind { get; set; }
    public Guid Id { get; set; }
    public string? Version { get; set; }
}

public class OfflineCheckVM
{
    public bool Allowed { get; set; }
    public bool RemoveAll { get; set; }
    public string? DeviceKey { get; set; }
    public long? ValidForSeconds { get; set; }
    public OfflineQuality BestQuality { get; set; }
    public IReadOnlyList<OpenTime>? OpenTimes { get; set; }
    public List<OfflineItemStateVM> Items { get; set; } = [];
}

public class OfflineItemStateVM
{
    public OfflineKind Kind { get; set; }
    public Guid Id { get; set; }
    public OfflineItemState State { get; set; }
}

public class OfflinePrepareRequest
{
    public List<OfflinePrepareItem> Items { get; set; } = [];
    public List<string>? AudioFormats { get; set; }
    public bool OnlyChoices { get; set; }
}

public class OfflinePrepareItem
{
    public OfflineKind Kind { get; set; }
    public Guid Id { get; set; }
    public Guid? VersionId { get; set; }
    public OfflineQuality Quality { get; set; }
}

public class OfflinePreparedVM
{
    public List<OfflineTitleVM> Items { get; set; } = [];
}

public class OfflineTitleVM
{
    public OfflineKind Kind { get; set; }
    public Guid Id { get; set; }
    public string? Type { get; set; }
    public OfflineStatus Status { get; set; }
    public string? Version { get; set; }
    public long? TotalBytes { get; set; }
    public bool IsEstimate { get; set; }
    public int? RetryAfterSeconds { get; set; }
    public double? Progress { get; set; }
    public string? Problem { get; set; }
    public List<OfflineChoiceVM> Choices { get; set; } = [];
    public List<OfflineFileVM> Files { get; set; } = [];
}

public class OfflineChoiceVM
{
    public OfflineQuality Quality { get; set; }
    public long? SizeBytes { get; set; }
    public bool IsEstimate { get; set; }
    public bool? PlaysHere { get; set; }
}

public class OfflineFileVM
{
    public OfflineFileRole Role { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public long? SizeBytes { get; set; }
    public string? ContentType { get; set; }
    public int? PartIndex { get; set; }
    public double? StartSeconds { get; set; }
    public double? DurationSeconds { get; set; }
    public string? Language { get; set; }
    public string? Label { get; set; }
    public bool? IsForced { get; set; }
    public bool? IsHearingImpaired { get; set; }
}

public class OfflineProgressRequest
{
    public List<OfflineProgressEntry> Entries { get; set; } = [];
}

public class OfflineProgressEntry
{
    public Guid Key { get; set; }
    public OfflineKind Kind { get; set; }
    public Guid Id { get; set; }
    public OfflineAction Action { get; set; }
    public double SecondsAgo { get; set; }
    public string? DeviceName { get; set; }
    public double? PositionSeconds { get; set; }
    public string? Locator { get; set; }
    public double? Progress { get; set; }
    public int? PageIndex { get; set; }
    public double? StartedSecondsAgo { get; set; }
    public double? PlayedSeconds { get; set; }
    public bool Completed { get; set; }
    public AnnotationKind? AnnotationKind { get; set; }
    public string? QuotedText { get; set; }
    public string? Note { get; set; }
    public string? Color { get; set; }
}

public class OfflineProgressVM
{
    public List<OfflineEntryResultVM> Results { get; set; } = [];
}

public class OfflineEntryResultVM
{
    public Guid Key { get; set; }
    public OfflineEntryState State { get; set; }
}
