using Microsoft.EntityFrameworkCore;
using Vora.Application.Streaming;

namespace Vora.Infrastructure.Persistence.Repositories;

internal static class StreamSessionSeals
{
    public static Task<List<Guid>> SealWhatCouldComeBackAsync(VoraDbContext context, Guid profileId, Guid[]? mediaItemIds)
    {
        var now = DateTime.UtcNow;
        var mayComeBack = now - StreamManager.SweptSessionsComeBackWithin;
        var quietSince = now - StreamManager.QuietSessionsEndAfter;
        var everyTitle = mediaItemIds == null;
        var titles = mediaItemIds ?? [];
        return context.Database
            .SqlQuery<Guid>($@"WITH target AS (SELECT ""Id"", ""EndedAt"" IS NULL AS ""WasPlaying"" FROM ""StreamSessions"" WHERE ""UserProfileId"" = {profileId} AND ""ExtraId"" IS NULL AND ({everyTitle} OR ""MediaItemId"" = ANY({titles})) AND ""LastPingAt"" >= {mayComeBack} AND (""EndedAt"" = ""LastPingAt"" OR (""EndedAt"" IS NULL AND ""LastPingAt"" < {quietSince})) FOR UPDATE),
ended AS (UPDATE ""StreamSessions"" AS s SET ""EndedAt"" = s.""LastPingAt"" + interval '1 microsecond' FROM target WHERE s.""Id"" = target.""Id"" RETURNING s.""Id"", target.""WasPlaying"")
SELECT ""Id"" AS ""Value"" FROM ended WHERE ""WasPlaying""")
            .ToListAsync();
    }
}
