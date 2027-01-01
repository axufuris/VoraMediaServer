using System.Linq.Expressions;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Users.ViewModels;

public class UserProfileVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsAdmin { get; set; }
    public string? ProfileImageUrl { get; set; }
    public bool HasPin { get; set; }
    public bool BlockUnratedContent { get; set; }
    public bool HasAllLibraryAccess { get; set; }
    public List<Guid> AllowedLibraryIds { get; set; } = new();
    public bool HasAllIptvAccess { get; set; }
    public List<Guid> AllowedIptvPlaylistIds { get; set; } = new();
    public List<string> AllowedMovieRatings { get; set; } = new();
    public List<string> AllowedTvRatings { get; set; } = new();
    public List<string> AllowedMusicRatings { get; set; } = new();
    public List<string> AllowedBookRatings { get; set; } = new();
    public List<string> AllowedComicRatings { get; set; } = new();
    public List<ProfileScheduleVM> AccessSchedules { get; set; } = new();
    public bool CanRecordLiveTv { get; set; }
    public bool CanAddCustomPodcastFeeds { get; set; }
    public string? LastFmUsername { get; set; }
    public string? ListenBrainzUsername { get; set; }
    public string? ShowtimesLocation { get; set; }
    public bool AiMusicPlaylistsEnabled { get; set; } = true;
    public bool AutoSkipIntro { get; set; }
    public bool AutoSkipCredits { get; set; }
    public bool AutoPlayNext { get; set; } = true;
    public UpNextOrder UpNextOrder { get; set; }
    public EpisodeLayout EpisodeLayout { get; set; }
    public int MinimumCreditsSceneSeconds { get; set; }

    public static Expression<Func<UserProfile, UserProfileVM>> Projection =>
        p => new UserProfileVM
        {
            Id = p.Id,
            Name = p.Name,
            IsAdmin = p.IsAdmin,
            ProfileImageUrl = p.ProfileImageUrl,
            HasPin = p.PinHash != null && p.PinHash != "",
            BlockUnratedContent = p.BlockUnratedContent,
            HasAllLibraryAccess = p.HasAllLibraryAccess,
            AllowedLibraryIds = p.AllowedLibraryIds,
            HasAllIptvAccess = p.HasAllIptvAccess,
            AllowedIptvPlaylistIds = p.AllowedIptvPlaylistIds,
            AllowedMovieRatings = p.AllowedMovieRatings,
            AllowedTvRatings = p.AllowedTvRatings,
            AllowedMusicRatings = p.AllowedMusicRatings,
            AllowedBookRatings = p.AllowedBookRatings,
            AllowedComicRatings = p.AllowedComicRatings,
            CanRecordLiveTv = p.CanRecordLiveTv,
            CanAddCustomPodcastFeeds = p.CanAddCustomPodcastFeeds,
            LastFmUsername = p.LastFmUsername,
            ListenBrainzUsername = p.ListenBrainzUsername,
            ShowtimesLocation = p.ShowtimesLocation,
            AiMusicPlaylistsEnabled = p.AiMusicPlaylistsEnabled,
            AutoSkipIntro = p.AutoSkipIntro,
            AutoSkipCredits = p.AutoSkipCredits,
            AutoPlayNext = p.AutoPlayNext,
            UpNextOrder = p.UpNextOrder,
            EpisodeLayout = p.EpisodeLayout,
            MinimumCreditsSceneSeconds = p.MinimumCreditsSceneSeconds,
            AccessSchedules = p.AccessSchedules.Select(s => new ProfileScheduleVM
            {
                DayOfWeek = (int)s.DayOfWeek,
                StartTime = s.StartTime.ToString(@"hh\:mm"),
                EndTime = s.EndTime.ToString(@"hh\:mm"),
                TimeZone = s.TimeZone
            }).ToList()
        };
}