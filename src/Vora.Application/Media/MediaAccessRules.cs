using System.Linq.Expressions;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Application.Media;

public static class MediaAccessRules
{
    public static bool IsRestricted(this MediaAccessFilter access) =>
        !access.HasAllLibraryAccess
        || access.AllowedMovieRatings.Count > 0
        || access.AllowedTvRatings.Count > 0
        || access.BlockUnratedContent;

    public static bool LimitsAnyTitle(this MediaAccessFilter access) =>
        access.IsRestricted()
        || access.AllowedMusicRatings.Count > 0
        || access.AllowedBookRatings.Count > 0
        || access.AllowedComicRatings.Count > 0;

    public static bool LimitsAnyRating(this MediaAccessFilter access) =>
        access.AllowedMovieRatings.Count > 0
        || access.AllowedTvRatings.Count > 0
        || access.AllowedMusicRatings.Count > 0
        || access.AllowedBookRatings.Count > 0
        || access.AllowedComicRatings.Count > 0
        || access.BlockUnratedContent;

    public static Expression<Func<MediaItem, bool>> Visible(MediaAccessFilter access) =>
        Allowed(access).And(m => !(m is Book) && !(m is ComicSeries) && !(m is ComicIssue));

    public static Expression<Func<MediaItem, bool>> InCollections(MediaAccessFilter access)
    {
        var ebooks = access.CollectedReading.Contains(LibraryType.EBook);
        var audiobooks = access.CollectedReading.Contains(LibraryType.Audiobook);
        var comics = access.CollectedReading.Contains(LibraryType.Comic);
        Expression<Func<MediaItem, bool>> drawn = m =>
            (!(m is Book) && !(m is ComicSeries) && !(m is ComicIssue))
            || (m.MissingSince == null
                && ((ebooks && m is Book && ((Book)m).Format == BookFormat.EBook)
                    || (audiobooks && m is Book && ((Book)m).Format == BookFormat.Audiobook)
                    || (comics && (m is ComicSeries || m is ComicIssue))));
        if (access.HidesProtectedBooks && ebooks) drawn = drawn.And(NotHiddenAsProtected);
        return access.LimitsAnyTitle() ? Allowed(access).And(drawn) : drawn;
    }

    private static readonly Expression<Func<MediaItem, bool>> NotHiddenAsProtected =
        m => !(m is Book) || !((Book)m).IsProtected || !m.Library.HideProtectedBooks;

    public static Expression<Func<MediaItem, bool>> Openable(MediaAccessFilter access) =>
        access.HidesProtectedBooks ? Allowed(access).And(NotHiddenAsProtected) : Allowed(access);

    private static Expression<Func<MediaItem, bool>> Allowed(MediaAccessFilter access)
    {
        Expression<Func<MediaItem, bool>> visible = m => m.MissingSince == null;

        if (!access.HasAllLibraryAccess)
        {
            var allowedLibs = access.AllowedLibraryIds;
            visible = visible.And(m => allowedLibs.Contains(m.LibraryId));
        }

        var allowedMovieRatings = access.AllowedMovieRatings;
        var allowedTvRatings = access.AllowedTvRatings;
        var allowedMusicRatings = access.AllowedMusicRatings;
        var allowedBookRatings = access.AllowedBookRatings;
        var allowedComicRatings = access.AllowedComicRatings;
        var blockUnrated = access.BlockUnratedContent;
        var restrictMovies = allowedMovieRatings.Count > 0;
        var restrictTv = allowedTvRatings.Count > 0;
        var restrictMusic = allowedMusicRatings.Count > 0;
        if (!access.LimitsAnyRating()) return visible;

        var movieRule = Rating(allowedMovieRatings, restrictMovies, blockUnrated);
        var tvRule = Rating(allowedTvRatings, restrictTv, blockUnrated);
        var musicRule = Rating(allowedMusicRatings, restrictMusic, blockUnrated);
        var bookRule = Rating(allowedBookRatings, allowedBookRatings.Count > 0, blockUnrated: true);
        var comicRule = Rating(allowedComicRatings, allowedComicRatings.Count > 0, blockUnrated: true);

        return visible.And(Either(
            Of<Movie>(movieRule, m => m.ContentRating),
            Of<TvShow>(tvRule, m => m.ContentRating),
            Of<Season>(tvRule, m => ((Season)m).ContentRating ?? ((Season)m).TvShow.ContentRating),
            Of<Episode>(tvRule, m => ((Episode)m).ContentRating ?? ((Episode)m).Season.ContentRating ?? ((Episode)m).Season.TvShow.ContentRating),
            Of<Track>(musicRule, m => m.ContentRating),
            Of<Book>(bookRule, m => m.ContentRating ?? m.Library.DefaultAgeRating),
            Of<ComicSeries>(comicRule, m => m.ContentRating ?? m.Library.DefaultAgeRating),
            Of<ComicIssue>(comicRule, m => ((ComicIssue)m).ContentRating ?? ((ComicIssue)m).ComicSeries.ContentRating ?? m.Library.DefaultAgeRating)));
    }

    private static Expression<Func<string?, bool>> Rating(List<string> allowed, bool restrict, bool blockUnrated)
    {
        var unrated = ContentRatingLabels.UnratedUpper;
        return r => r != null && r.Trim() != "" && !unrated.Contains(r.Trim().ToUpper())
            ? !restrict || allowed.Contains(r)
            : !blockUnrated && (r == null || !restrict || allowed.Contains(r));
    }

    private static Expression<Func<MediaItem, bool>> Of<T>(Expression<Func<string?, bool>> rule, Expression<Func<MediaItem, string?>> rating) where T : MediaItem
    {
        var m = rating.Parameters[0];
        var applied = new Substitution(rule.Parameters[0], rating.Body).Visit(rule.Body);
        return Expression.Lambda<Func<MediaItem, bool>>(Expression.AndAlso(Expression.TypeIs(m, typeof(T)), applied), m);
    }

    private static Expression<Func<MediaItem, bool>> Either(params Expression<Func<MediaItem, bool>>[] rules)
    {
        var m = rules[0].Parameters[0];
        var body = rules.Skip(1).Aggregate(rules[0].Body, (acc, rule) =>
            Expression.OrElse(acc, new Substitution(rule.Parameters[0], m).Visit(rule.Body)));
        return Expression.Lambda<Func<MediaItem, bool>>(body, m);
    }

    private static Expression<Func<MediaItem, bool>> And(this Expression<Func<MediaItem, bool>> left, Expression<Func<MediaItem, bool>> right)
    {
        var body = new Substitution(right.Parameters[0], left.Parameters[0]).Visit(right.Body);
        return Expression.Lambda<Func<MediaItem, bool>>(Expression.AndAlso(left.Body, body), left.Parameters);
    }

    private sealed class Substitution(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) =>
            node == from ? to : base.VisitParameter(node);
    }
}
