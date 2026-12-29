using Vora.Domain.Entities.Media;
using Vora.Plugins.Dtos;

namespace Vora.Application.Metadata;

public enum MatchOutcome
{
    TitleGone,
    LookupFailed,
    Kept,
    Forgotten
}

public sealed record MatchApplied(MatchOutcome Outcome, ExternalIdSet Ids);

public sealed record MatchIdentity(string? TmdbId, string? ImdbId, string? TvdbId, IReadOnlyList<string> LockedFields)
{
    public static MatchIdentity Of(MediaItem item) => new(item.TmdbId, item.ImdbId, item.TvdbId, item.LockedFields.ToList());

    public static void Choose(MediaItem item, ExternalIdSet ids)
    {
        MediaMatchIds.Assign(item, ids);
        item.UnlockField(MediaMatchManager.UnmatchedLock);
        item.LockField(MediaMatchManager.MatchLock);
    }

    public void RestoreTo(MediaItem item)
    {
        item.TmdbId = TmdbId;
        item.ImdbId = ImdbId;
        item.TvdbId = TvdbId;
        item.LockedFields.Clear();
        item.LockedFields.AddRange(LockedFields);
    }
}
