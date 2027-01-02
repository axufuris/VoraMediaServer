using System.Security.Claims;
using Vora.Application.Auth;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Application.Media.SmartPlaylists;
using Vora.Domain.Enums;

namespace Vora.Api.Extensions;

public static class AuthExtensions
{
    public static Guid? GetProfileId(this ClaimsPrincipal user)
    {
        var subClaim = user.FindFirst(ClaimTypes.NameIdentifier) ?? user.FindFirst("sub");
        var accountIdClaim = user.FindFirst("accountId");

        if (accountIdClaim != null && Guid.TryParse(accountIdClaim.Value, out _))
        {
            if (subClaim != null && Guid.TryParse(subClaim.Value, out var profileId))
            {
                return profileId;
            }
            return null;
        }

        if (subClaim != null && Guid.TryParse(subClaim.Value, out var legacyId))
        {
            return legacyId;
        }

        return null;
    }

    public static bool IsAccountWithoutProfile(this ClaimsPrincipal user) => user.HasClaim(AccountSignIn.ClaimType, AccountSignIn.ClaimValue);

    public static Guid? GetAccountId(this ClaimsPrincipal user)
    {
        var accountIdClaim = user.FindFirst("accountId");
        if (accountIdClaim != null && Guid.TryParse(accountIdClaim.Value, out var accountId))
        {
            return accountId;
        }

        var subClaim = user.FindFirst(ClaimTypes.NameIdentifier) ?? user.FindFirst("sub");
        if (subClaim != null && Guid.TryParse(subClaim.Value, out var legacyId))
        {
            return legacyId;
        }

        return null;
    }

    public static bool HasAllLibraryAccess(this ClaimsPrincipal user)
    {
        var claim = user.FindFirst("hasAllLibraryAccess");
        return claim != null && bool.TryParse(claim.Value, out var value) && value;
    }

    public static List<Guid> GetAllowedLibraryIds(this ClaimsPrincipal user)
    {
        return user.FindAll("allowedLibrary")
            .Select(c => Guid.TryParse(c.Value, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .ToList();
    }

    public static List<string> GetAllowedMovieRatings(this ClaimsPrincipal user)
    {
        return user.FindAll("allowedMovieRating").Select(c => c.Value).ToList();
    }

    public static List<string> GetAllowedTvRatings(this ClaimsPrincipal user)
    {
        return user.FindAll("allowedTvRating").Select(c => c.Value).ToList();
    }

    public static List<string> GetAllowedMusicRatings(this ClaimsPrincipal user)
    {
        return user.FindAll("allowedMusicRating").Select(c => c.Value).ToList();
    }

    public static List<string> GetAllowedBookRatings(this ClaimsPrincipal user)
    {
        return user.FindAll("allowedBookRating").Select(c => c.Value).ToList();
    }

    public static List<string> GetAllowedComicRatings(this ClaimsPrincipal user)
    {
        return user.FindAll("allowedComicRating").Select(c => c.Value).ToList();
    }

    public static bool BlockUnratedContent(this ClaimsPrincipal user)
    {
        var claim = user.FindFirst("blockUnrated");
        return claim != null && bool.TryParse(claim.Value, out var value) && value;
    }

    // The one place a request's music access is decided. The music and smart
    // playlist endpoints each built their own copy of this, and both passed the
    // profile's cross-media hasAllRatings through — so restricting a child's
    // movies silently restricted their music to untagged tracks only. Whether
    // music is restricted now follows from the music allowlist alone, which
    // MusicAccessFilter computes rather than accepting.
    public static MusicAccessFilter GetMusicAccessFilter(this ClaimsPrincipal user) => new()
    {
        HasAllLibraryAccess = user.HasAllLibraryAccess(),
        AllowedLibraryIds = user.GetAllowedLibraryIds(),
        AllowedRatings = user.GetAllowedMusicRatings(),
        BlockUnratedContent = user.BlockUnratedContent()
    };

    public static MediaAccessFilter GetMediaAccessFilter(this ClaimsPrincipal user, IReadOnlyCollection<LibraryType>? collectedReading = null) => new()
    {
        CollectedReading = collectedReading ?? [],
        HidesProtectedBooks = !user.IsAdmin(),
        AllowedBookRatings = user.GetAllowedBookRatings(),
        AllowedComicRatings = user.GetAllowedComicRatings(),
        HasAllLibraryAccess = user.HasAllLibraryAccess(),
        AllowedLibraryIds = user.GetAllowedLibraryIds(),
        AllowedMovieRatings = user.GetAllowedMovieRatings(),
        AllowedTvRatings = user.GetAllowedTvRatings(),
        AllowedMusicRatings = user.GetAllowedMusicRatings(),
        BlockUnratedContent = user.BlockUnratedContent()
    };

    public static PlaylistAccessFilter GetPlaylistAccessFilter(this ClaimsPrincipal user) => new()
    {
        HasAllLibraryAccess = user.HasAllLibraryAccess(),
        AllowedLibraryIds = user.GetAllowedLibraryIds(),
        AllowedMovieRatings = user.GetAllowedMovieRatings(),
        AllowedTvRatings = user.GetAllowedTvRatings(),
        AllowedMusicRatings = user.GetAllowedMusicRatings(),
        BlockUnratedContent = user.BlockUnratedContent()
    };

    public static bool CanTimeshiftIptv(this ClaimsPrincipal user)
    {
        if (user.IsAdmin()) return true;
        var claim = user.FindFirst("canTimeshiftIptv");
        return claim != null && bool.TryParse(claim.Value, out var value) && value;
    }

    public static bool CanRecordLiveTv(this ClaimsPrincipal user)
    {
        if (user.IsAdmin()) return true;
        var claim = user.FindFirst("canRecordLiveTv");
        return claim != null && bool.TryParse(claim.Value, out var value) && value;
    }

    public static bool CanAddCustomPodcastFeeds(this ClaimsPrincipal user)
    {
        var claim = user.FindFirst("canAddCustomPodcastFeeds");
        return claim != null && bool.TryParse(claim.Value, out var value) && value;
    }

    // Nothing on a profile says it is a child's; a rating limit is what marks
    // one. Such a profile keeps its history, and only a server admin clears it.
    public static bool CanRemoveHistory(this ClaimsPrincipal user) =>
        user.IsAdmin() || (user.GetProfileId() is not null && !user.HasRatingLimits());

    private static bool HasRatingLimits(this ClaimsPrincipal user) =>
        DeniedBy(user, "hasAllRatings") || user.BlockUnratedContent();

    public static bool CanUseDiscover(this ClaimsPrincipal user) => !DeniedBy(user, "canUseDiscover");

    public static bool CanUseReleaseCalendar(this ClaimsPrincipal user) => !DeniedBy(user, "canUseReleaseCalendar");

    public static bool CanSearchSubtitles(this ClaimsPrincipal user) => !DeniedBy(user, "canSearchSubtitles");

    public static bool CanUseReadAlong(this ClaimsPrincipal user) => !DeniedBy(user, "canUseReadAlong");

    public static bool CanDownloadBookFiles(this ClaimsPrincipal user) => user.IsAdmin() || GrantedBy(user, "canDownloadBookFiles");

    public static OfflineQuality BestOfflineQuality(this ClaimsPrincipal user) =>
        Enum.TryParse<OfflineQuality>(user.FindFirst("bestOfflineQuality")?.Value, out var quality) && Enum.IsDefined(quality) ? quality : OfflineQuality.Original;

    public static bool CanSaveOffline(this ClaimsPrincipal user) => user.IsAdmin() || GrantedBy(user, "canSaveOffline");

    private static bool GrantedBy(ClaimsPrincipal user, string claimType) =>
        user.FindFirst(claimType) is { } claim && bool.TryParse(claim.Value, out var value) && value;

    private static bool DeniedBy(ClaimsPrincipal user, string claimType) =>
        user.FindFirst(claimType) is { } claim && bool.TryParse(claim.Value, out var value) && !value;

    public static Guid? GetApiKeyId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirst(ApiKeyManager.KeyIdClaim)?.Value, out var id) ? id : null;

    public static string GetApiKeyName(this ClaimsPrincipal user) => user.FindFirst(ApiKeyManager.KeyNameClaim)?.Value ?? string.Empty;

    public static List<string> GetApiScopes(this ClaimsPrincipal user) =>
        user.FindAll(ApiKeyManager.ScopeClaim).Select(c => c.Value).ToList();

    public static bool IsAdmin(this ClaimsPrincipal user)
    {
        var claim = user.FindFirst("isAdmin");
        return claim != null && bool.TryParse(claim.Value, out var value) && value;
    }
}
