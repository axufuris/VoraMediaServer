using Microsoft.EntityFrameworkCore;
using Vora.Domain.Entities.Collections;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Entities.Users;

namespace Vora.Infrastructure.Persistence.Repositories;

internal static class ItemMerge
{
    public static async Task MoveUserDataAsync(VoraDbContext context, Guid fromItemId, Guid toItemId)
    {
        var fromStates = await context.Set<UserMediaState>().Where(u => u.MediaItemId == fromItemId).ToListAsync();
        if (fromStates.Count > 0)
        {
            var toStates = (await context.Set<UserMediaState>().Where(u => u.MediaItemId == toItemId).ToListAsync())
                .GroupBy(u => u.ProfileId).ToDictionary(g => g.Key, g => g.First());

            foreach (var from in fromStates)
            {
                if (toStates.TryGetValue(from.ProfileId, out var to))
                {
                    to.IsPlayed = to.IsPlayed || from.IsPlayed;
                    to.ResumePositionSeconds = Math.Max(to.ResumePositionSeconds, from.ResumePositionSeconds);
                    to.LastPlayedAt = to.LastPlayedAt >= from.LastPlayedAt ? to.LastPlayedAt : from.LastPlayedAt;
                    to.IsHiddenFromContinueWatching = to.IsHiddenFromContinueWatching && from.IsHiddenFromContinueWatching;
                    to.StateChangedAt = from.StateChangedAt > to.StateChangedAt || to.StateChangedAt == null ? from.StateChangedAt : to.StateChangedAt;
                    context.Remove(from);
                }
                else
                {
                    from.MediaItemId = toItemId;
                    toStates[from.ProfileId] = from;
                }
            }
        }

        var fromRatings = await context.Set<UserMediaRating>().Where(u => u.MediaItemId == fromItemId).ToListAsync();
        if (fromRatings.Count > 0)
        {
            var toRatings = (await context.Set<UserMediaRating>().Where(u => u.MediaItemId == toItemId).ToListAsync())
                .GroupBy(u => u.ProfileId).ToDictionary(g => g.Key, g => g.First());

            foreach (var from in fromRatings)
            {
                if (toRatings.TryGetValue(from.ProfileId, out var to))
                {
                    to.Rating = Math.Max(to.Rating, from.Rating);
                    to.RatedAt = to.RatedAt >= from.RatedAt ? to.RatedAt : from.RatedAt;
                    context.Remove(from);
                }
                else
                {
                    from.MediaItemId = toItemId;
                    toRatings[from.ProfileId] = from;
                }
            }
        }
    }

    public static async Task MoveReadingDataAsync(VoraDbContext context, Guid fromItemId, Guid toItemId, CancellationToken cancellationToken)
    {
        var places = await context.UserReadingStates.Where(s => s.MediaItemId == toItemId).ToDictionaryAsync(s => s.ProfileId, cancellationToken);
        foreach (var from in await context.UserReadingStates.Where(s => s.MediaItemId == fromItemId).ToListAsync(cancellationToken))
        {
            if (!places.TryGetValue(from.ProfileId, out var to))
            {
                from.MediaItemId = toItemId;
                continue;
            }
            if (from.LastReadAt > to.LastReadAt || to.LastReadAt == null)
            {
                (to.PositionSeconds, to.Locator, to.PageIndex, to.Progress) = (from.PositionSeconds, from.Locator, from.PageIndex, from.Progress);
                (to.IsHiddenFromContinue, to.DeviceName, to.LastReadAt) = (from.IsHiddenFromContinue, from.DeviceName, from.LastReadAt);
            }
            to.IsFinished = to.IsFinished || from.IsFinished;
            to.TimesFinished = Math.Max(to.TimesFinished, from.TimesFinished);
            to.FinishedAt = to.FinishedAt > from.FinishedAt || from.FinishedAt == null ? to.FinishedAt : from.FinishedAt;
            to.StartedAt = to.StartedAt < from.StartedAt || from.StartedAt == null ? to.StartedAt : from.StartedAt;
            to.UpdatedAt = DateTime.UtcNow;
            context.Remove(from);
        }

        foreach (var entry in await context.ReadingHistory.Where(h => h.MediaItemId == fromItemId).ToListAsync(cancellationToken)) entry.MediaItemId = toItemId;
        foreach (var note in await context.UserAnnotations.Where(a => a.MediaItemId == fromItemId).ToListAsync(cancellationToken)) note.MediaItemId = toItemId;

        var fans = await context.ProfileFavorites.Where(f => f.MediaItemId == toItemId).Select(f => f.ProfileId).ToHashSetAsync(cancellationToken);
        foreach (var favorite in await context.ProfileFavorites.Where(f => f.MediaItemId == fromItemId).ToListAsync(cancellationToken))
        {
            if (fans.Add(favorite.ProfileId)) favorite.MediaItemId = toItemId;
            else context.Remove(favorite);
        }

        var playlists = await context.Set<PlaylistItem>().Where(i => i.MediaItemId == toItemId).Select(i => i.PlaylistId).ToHashSetAsync(cancellationToken);
        foreach (var entry in await context.Set<PlaylistItem>().Where(i => i.MediaItemId == fromItemId).ToListAsync(cancellationToken))
        {
            if (playlists.Add(entry.PlaylistId)) entry.MediaItemId = toItemId;
            else context.Remove(entry);
        }

        var wanting = await context.UserWatchlistItems.Where(w => w.MediaItemId == toItemId).Select(w => w.ProfileId).ToHashSetAsync(cancellationToken);
        foreach (var wanted in await context.UserWatchlistItems.Where(w => w.MediaItemId == fromItemId).ToListAsync(cancellationToken))
        {
            if (wanting.Add(wanted.ProfileId)) wanted.MediaItemId = toItemId;
            else context.Remove(wanted);
        }
    }

    public static async Task MoveCollectionMembershipsAsync(VoraDbContext context, Guid fromItemId, Guid toItemId)
    {
        var fromMemberships = await context.Set<CollectionItem>()
            .Where(ci => ci.MediaItemId == fromItemId)
            .ToListAsync();
        if (fromMemberships.Count == 0)
        {
            return;
        }

        var keeperCollections = (await context.Set<CollectionItem>()
            .Where(ci => ci.MediaItemId == toItemId)
            .Select(ci => ci.CollectionId)
            .ToListAsync()).ToHashSet();

        foreach (var membership in fromMemberships)
        {
            context.Remove(membership);

            if (keeperCollections.Add(membership.CollectionId))
            {
                context.Add(new CollectionItem
                {
                    CollectionId = membership.CollectionId,
                    MediaItemId = toItemId,
                    SortOrder = membership.SortOrder,
                    InUniverseYear = membership.InUniverseYear,
                    AddedAt = membership.AddedAt
                });
            }
        }
    }
}
