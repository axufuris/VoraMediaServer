using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Vora.Application.Iptv;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Auth;

public static class ProfileAccessClaims
{
    public static bool IsServerAdmin(User account, UserProfile profile) => account.IsAdmin && profile.IsAdmin;

    public static List<Claim> For(User account, UserProfile profile)
    {
        var hasAllAccess = account.HasAllLibraryAccess && profile.HasAllLibraryAccess;
        var hasAllRatings = profile.AllowedMovieRatings.Count == 0
            && profile.AllowedTvRatings.Count == 0
            && profile.AllowedMusicRatings.Count == 0
            && profile.AllowedBookRatings.Count == 0
            && profile.AllowedComicRatings.Count == 0;
        var schedulesJson = JsonSerializer.Serialize(profile.AccessSchedules.Select(s => new
        {
            dayOfWeek = s.DayOfWeek,
            startTime = s.StartTime,
            endTime = s.EndTime
        }));

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, profile.Id.ToString()),
            new("accountId", account.Id.ToString()),
            new("hasAllLibraryAccess", hasAllAccess.ToString()),
            new("accessSchedules", schedulesJson),
            new("hasAllRatings", hasAllRatings.ToString()),
            new("blockUnrated", profile.BlockUnratedContent.ToString()),
            new("canTimeshiftIptv", account.CanTimeshiftIptv.ToString()),
            new("canRecordLiveTv", LiveTvPermissions.CanRecord(account, profile).ToString()),
            new("canAddCustomPodcastFeeds", ((account.IsAdmin || account.CanAddCustomPodcastFeeds) && (profile.IsAdmin || profile.CanAddCustomPodcastFeeds)).ToString()),
            new("canUseDiscover", (account.IsAdmin || account.CanUseDiscover).ToString()),
            new("canUseReleaseCalendar", (account.IsAdmin || account.CanUseReleaseCalendar).ToString()),
            new("canSearchSubtitles", (account.IsAdmin || account.CanSearchSubtitles).ToString()),
            new("canUseReadAlong", (account.IsAdmin || account.CanUseReadAlong).ToString()),
            new("canDownloadBookFiles", (account.IsAdmin || account.CanDownloadBookFiles).ToString()),
            new("canSaveOffline", (account.IsAdmin || account.CanSaveOffline).ToString()),
            new("bestOfflineQuality", (account.IsAdmin ? OfflineQuality.Original : account.BestOfflineQuality).ToString())
        };

        if (!hasAllAccess)
        {
            claims.AddRange(EffectiveLibraries(account, profile).Select(libId => new Claim("allowedLibrary", libId.ToString())));
        }

        if (!hasAllRatings)
        {
            claims.AddRange(profile.AllowedMovieRatings.Select(r => new Claim("allowedMovieRating", r)));
            claims.AddRange(profile.AllowedTvRatings.Select(r => new Claim("allowedTvRating", r)));
            claims.AddRange(profile.AllowedMusicRatings.Select(r => new Claim("allowedMusicRating", r)));
            claims.AddRange(profile.AllowedBookRatings.Select(r => new Claim("allowedBookRating", r)));
            claims.AddRange(profile.AllowedComicRatings.Select(r => new Claim("allowedComicRating", r)));
        }

        return claims;
    }

    private static List<Guid> EffectiveLibraries(User account, UserProfile profile)
    {
        if (account.HasAllLibraryAccess)
        {
            return profile.AllowedLibraryIds;
        }

        if (profile.HasAllLibraryAccess)
        {
            return account.AllowedLibraryIds;
        }

        return account.AllowedLibraryIds.Intersect(profile.AllowedLibraryIds).ToList();
    }
}
