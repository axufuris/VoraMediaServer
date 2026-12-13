using System.Linq.Expressions;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Application.Libraries.ViewModels;

public static class TitleTrailer
{
    public static Expression<Func<MediaItem, Guid?>> Id =>
        item => item is Episode
            ? ((Episode)item).Season.Extras
                .Where(extra => extra.ExtraType == MediaExtraType.Trailer)
                .OrderBy(extra => extra.Title).ThenBy(extra => extra.Id)
                .Select(extra => (Guid?)extra.Id)
                .FirstOrDefault()
                ?? ((Episode)item).Season.TvShow.Extras
                    .Where(extra => extra.ExtraType == MediaExtraType.Trailer)
                    .OrderBy(extra => extra.Title).ThenBy(extra => extra.Id)
                    .Select(extra => (Guid?)extra.Id)
                    .FirstOrDefault()
            : item is Season
                ? ((Season)item).Extras
                    .Where(extra => extra.ExtraType == MediaExtraType.Trailer)
                    .OrderBy(extra => extra.Title).ThenBy(extra => extra.Id)
                    .Select(extra => (Guid?)extra.Id)
                    .FirstOrDefault()
                    ?? ((Season)item).TvShow.Extras
                        .Where(extra => extra.ExtraType == MediaExtraType.Trailer)
                        .OrderBy(extra => extra.Title).ThenBy(extra => extra.Id)
                        .Select(extra => (Guid?)extra.Id)
                        .FirstOrDefault()
                : item.Extras
                    .Where(extra => extra.ExtraType == MediaExtraType.Trailer)
                    .OrderBy(extra => extra.Title).ThenBy(extra => extra.Id)
                    .Select(extra => (Guid?)extra.Id)
                    .FirstOrDefault();
}
