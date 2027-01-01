using Vora.Application.Media;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Requests;

public static class ReadingRequestLimits
{
    public static bool MayRequest(User account, UserProfile profile) => !new MediaAccessFilter
    {
        HasAllLibraryAccess = account.HasAllLibraryAccess && profile.HasAllLibraryAccess,
        AllowedMovieRatings = profile.AllowedMovieRatings,
        AllowedTvRatings = profile.AllowedTvRatings,
        AllowedMusicRatings = profile.AllowedMusicRatings,
        AllowedBookRatings = profile.AllowedBookRatings,
        AllowedComicRatings = profile.AllowedComicRatings,
        BlockUnratedContent = profile.BlockUnratedContent
    }.LimitsAnyTitle();
}
