using Microsoft.EntityFrameworkCore;
using Vora.Domain.Entities.Collections;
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
