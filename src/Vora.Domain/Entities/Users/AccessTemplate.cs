using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Users;

public class AccessTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public string? Description { get; set; }
    public bool IsDefault { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public bool HasAllLibraryAccess { get; set; } = true;
    public List<Guid> AllowedLibraryIds { get; set; } = new();

    public bool HasAllIptvAccess { get; set; } = true;
    public List<Guid> AllowedIptvPlaylistIds { get; set; } = new();

    public bool CanRequestMedia { get; set; }
    public AccountRequestApproval RequestApproval { get; set; }
    public bool EnableAiRecommendations { get; set; }

    public bool CanRecordLiveTv { get; set; }
    public long DvrStorageQuotaBytes { get; set; }

    public bool CanTimeshiftIptv { get; set; }

    public bool CanAddCustomPodcastFeeds { get; set; }

    public bool CanUseDiscover { get; set; } = true;
    public bool CanUseReleaseCalendar { get; set; } = true;
    public bool CanSearchSubtitles { get; set; } = true;
    public bool CanUseReadAlong { get; set; } = true;
    public bool CanDownloadBookFiles { get; set; }
    public bool CanSaveOffline { get; set; }
    public OfflineQuality BestOfflineQuality { get; set; }

    public void ApplyTo(User user)
    {
        user.AccessTemplateId = Id;
        user.HasAllLibraryAccess = HasAllLibraryAccess;
        user.AllowedLibraryIds = new List<Guid>(AllowedLibraryIds);
        user.HasAllIptvAccess = HasAllIptvAccess;
        user.AllowedIptvPlaylistIds = new List<Guid>(AllowedIptvPlaylistIds);
        user.CanRequestMedia = CanRequestMedia;
        user.RequestApproval = RequestApproval;
        user.EnableAiRecommendations = EnableAiRecommendations;
        user.CanRecordLiveTv = CanRecordLiveTv;
        user.DvrStorageQuotaBytes = DvrStorageQuotaBytes;
        user.CanTimeshiftIptv = CanTimeshiftIptv;
        user.CanAddCustomPodcastFeeds = CanAddCustomPodcastFeeds;
        user.CanUseDiscover = CanUseDiscover;
        user.CanUseReleaseCalendar = CanUseReleaseCalendar;
        user.CanSearchSubtitles = CanSearchSubtitles;
        user.CanUseReadAlong = CanUseReadAlong;
        user.CanDownloadBookFiles = CanDownloadBookFiles;
        user.CanSaveOffline = CanSaveOffline;
        user.BestOfflineQuality = BestOfflineQuality;
    }
}

public static class AccessTemplateLimits
{
    public const int NameLength = 100;
    public const int DescriptionLength = 500;
}
