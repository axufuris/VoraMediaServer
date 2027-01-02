using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Users;

public class UserProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public string? ProfileImageUrl { get; set; }
    public string? PinHash { get; set; }
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public bool IsAdmin { get; set; }

    public bool HasAllLibraryAccess { get; set; } = true;
    public List<Guid> AllowedLibraryIds { get; set; } = new();

    public bool HasAllIptvAccess { get; set; } = true;
    public List<Guid> AllowedIptvPlaylistIds { get; set; } = new();

    public bool BlockUnratedContent { get; set; }
    public List<string> AllowedMovieRatings { get; set; } = new();
    public List<string> AllowedTvRatings { get; set; } = new();
    public List<string> AllowedMusicRatings { get; set; } = new();
    public List<string> AllowedBookRatings { get; set; } = new();
    public List<string> AllowedComicRatings { get; set; } = new();

    public bool AutoApproveRequests { get; set; }
    public bool CanRecordLiveTv { get; set; }
    public bool CanAddCustomPodcastFeeds { get; set; } = true;

    public string? LastFmSessionKey { get; set; }
    public string? LastFmUsername { get; set; }
    public string? ListenBrainzToken { get; set; }
    public string? ListenBrainzUsername { get; set; }

    public string? ShowtimesLocation { get; set; }
    public string? EbookVoice { get; set; }
    public string? ComicVoice { get; set; }
    public string? ComicNarratorVoice { get; set; }
    public double? ReadAloudSpeed { get; set; }
    public string? EReaderAddress { get; set; }

    // A profile's own opt-out from AI playlists. When off, nothing about its
    // listening is sent to OpenAI, it gets no AI playlists or requests, and no
    // one can Blend with it.
    public bool AiMusicPlaylistsEnabled { get; set; } = true;

    public bool BookRecapsEnabled { get; set; }

    public string? RadioPrefsJson { get; set; }

    public bool AutoSkipIntro { get; set; }
    public bool AutoSkipCredits { get; set; }
    public bool AutoPlayNext { get; set; } = true;
    public UpNextOrder UpNextOrder { get; set; } = UpNextOrder.WhereILeftOff;
    public EpisodeLayout EpisodeLayout { get; set; } = EpisodeLayout.Row;
    public int MinimumCreditsSceneSeconds { get; set; } = 15;
    public bool SpoilerGuard { get; set; }
    public bool LinkedEditionsShareMarks { get; set; } = true;
    public bool AutoPlayNextBook { get; set; }

    public string? PreferredAudioLanguage { get; set; }
    public string? PreferredSubtitleLanguage { get; set; }
    public SubtitleMode? SubtitleMode { get; set; }
    public bool PreferHearingImpairedSubtitles { get; set; }

    public LibrarySortField? LibrarySort { get; set; }
    public bool LibrarySortDescending { get; set; }

    public string? ClientTemplateId { get; set; }
    public string? ScheduleOverrideTemplateId { get; set; }
    public Guid? ScheduleOverrideScheduleId { get; set; }

    public Guid UserId { get; set; }
    public virtual User User { get; set; } = null!;

    public virtual ICollection<ProfileDeviceSetting> DeviceSettings { get; set; } = new List<ProfileDeviceSetting>();
    public virtual ICollection<ProfileAccessSchedule> AccessSchedules { get; set; } = new List<ProfileAccessSchedule>();
}
