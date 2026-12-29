using Microsoft.EntityFrameworkCore;
using Vora.Application.Posters;

namespace Vora.Infrastructure.Persistence.Repositories;

internal static class OwnPosterWatch
{
    public static async Task<bool> ChangesWithoutAsync(VoraDbContext context, Guid mediaItemId, Guid partId)
    {
        if (!await context.MediaItems.AsNoTracking().AnyAsync(m => m.Id == mediaItemId && m.LastOverlayGeneratedAt != null)) return false;

        var parts = await context.MediaParts
            .AsNoTracking()
            .Include(p => p.AudioTracks)
            .Include(p => p.VideoTracks)
            .AsSplitQuery()
            .Where(p => p.MediaItemId == mediaItemId)
            .ToListAsync();
        var left = parts.Where(p => p.Id != partId).ToList();

        return left.Count > 0 && OverlayPartFacts.Of(parts) != OverlayPartFacts.Of(left);
    }
}
