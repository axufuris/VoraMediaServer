using System.Linq.Expressions;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Libraries.ViewModels;

public static class TitleTrailer
{
    public static Expression<Func<MediaItem, Guid?>> For(Guid? profileId, IQueryable<UserMediaState> states)
    {
        var item = Expression.Parameter(typeof(MediaItem), "item");
        var ofSeason = OfSeason(profileId, states);
        var body = Expression.Condition(
            Expression.TypeIs(item, typeof(Episode)),
            Rebind(ofSeason, Expression.Property(Expression.Convert(item, typeof(Episode)), nameof(Episode.Season))),
            Expression.Condition(
                Expression.TypeIs(item, typeof(Season)),
                Rebind(ofSeason, Expression.Convert(item, typeof(Season))),
                Rebind(Own, item)));
        return Expression.Lambda<Func<MediaItem, Guid?>>(body, item);
    }

    private static Expression<Func<MediaItem, Guid?>> Own =>
        item => item.Extras
            .Where(extra => extra.ExtraType == MediaExtraType.Trailer)
            .OrderBy(extra => extra.Title).ThenBy(extra => extra.Id)
            .Select(extra => (Guid?)extra.Id)
            .FirstOrDefault();

    private static Expression<Func<Season, Guid?>> OfSeason(Guid? profileId, IQueryable<UserMediaState> states) =>
        season => profileId != null
            && (season.TvShow.Seasons
                    .Where(other => other.MissingSince == null && other.SeasonNumber >= season.SeasonNumber)
                    .SelectMany(other => other.Episodes)
                    .Any(episode => episode.MissingSince == null && states.Any(state => state.ProfileId == profileId
                        && state.MediaItemId == episode.Id && (state.IsPlayed || state.ResumePositionSeconds > 0)))
                || season.TvShow.Seasons
                    .Where(other => other.MissingSince == null && other.SeasonNumber > 0 && other.SeasonNumber < season.SeasonNumber)
                    .SelectMany(other => other.Episodes)
                    .Where(episode => episode.MissingSince == null)
                    .OrderByDescending(episode => episode.Season.SeasonNumber)
                    .ThenByDescending(episode => episode.EndEpisodeNumber ?? episode.EpisodeNumber)
                    .ThenByDescending(episode => episode.Id)
                    .Take(1)
                    .Any(episode => states.Any(state => state.ProfileId == profileId && state.MediaItemId == episode.Id && state.IsPlayed)))
            ? season.Extras
                .Where(extra => extra.ExtraType == MediaExtraType.Trailer)
                .OrderBy(extra => extra.Title).ThenBy(extra => extra.Id)
                .Select(extra => (Guid?)extra.Id)
                .FirstOrDefault()
                ?? season.TvShow.Extras
                    .Where(extra => extra.ExtraType == MediaExtraType.Trailer)
                    .OrderBy(extra => extra.Title).ThenBy(extra => extra.Id)
                    .Select(extra => (Guid?)extra.Id)
                    .FirstOrDefault()
            : season.TvShow.Extras
                .Where(extra => extra.ExtraType == MediaExtraType.Trailer)
                .OrderBy(extra => extra.Title).ThenBy(extra => extra.Id)
                .Select(extra => (Guid?)extra.Id)
                .FirstOrDefault()
                ?? (season.SeasonNumber == 1
                    ? season.Extras
                        .Where(extra => extra.ExtraType == MediaExtraType.Trailer)
                        .OrderBy(extra => extra.Title).ThenBy(extra => extra.Id)
                        .Select(extra => (Guid?)extra.Id)
                        .FirstOrDefault()
                    : null);

    private static Expression Rebind<T>(Expression<Func<T, Guid?>> trailer, Expression target) =>
        new ParameterRebinder(trailer.Parameters[0], target).Visit(trailer.Body);

    private sealed class ParameterRebinder(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) =>
            node == from ? to : base.VisitParameter(node);
    }
}
