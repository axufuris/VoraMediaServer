using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Media.SmartPlaylists;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed partial class SmartPlaylistEvaluator
{
    private IQueryable<ReadingRow> BuildReadingRowQuery(SmartPlaylistDefinition definition, PlaylistMediaType mediaType, Guid profileId, PlaylistAccessFilter access)
    {
        if (!access.Shows(mediaType)) return ComicRows(access, profileId).Where(r => false);

        var rows = mediaType == PlaylistMediaType.Comics ? ComicRows(access, profileId) : BookRows(access, mediaType, profileId);
        var predicate = BuildGroupPredicate<ReadingRow>(definition.Root, (row, field) => IsKnownFor(mediaType, field) ? ReadingFieldAccessor(row, field) : null);
        return predicate == null ? rows : rows.Where(predicate);
    }

    private static bool IsKnownFor(PlaylistMediaType mediaType, SmartPlaylistField field) => field switch
    {
        SmartPlaylistField.StoryArc or SmartPlaylistField.Character => mediaType == PlaylistMediaType.Comics,
        SmartPlaylistField.Genre or SmartPlaylistField.Narrator or SmartPlaylistField.Language or SmartPlaylistField.DurationSeconds => mediaType != PlaylistMediaType.Comics,
        _ => true
    };

    private IQueryable<ReadingRow> BookRows(PlaylistAccessFilter access, PlaylistMediaType mediaType, Guid profileId)
    {
        var format = mediaType == PlaylistMediaType.Audiobooks ? BookFormat.Audiobook : BookFormat.EBook;
        var states = _context.UserReadingStates.Where(s => s.ProfileId == profileId);
        return PlaylistVisibility.ReadingVisibleTo(_context, access).AsNoTracking().OfType<Book>().Where(b => b.Format == format).Select(b => new ReadingRow
        {
            ItemId = b.Id,
            Title = b.Title,
            Author = b.Authors,
            Narrator = b.Narrators,
            SeriesName = b.Series != null ? b.Series.Name : null,
            SeriesNumber = b.SeriesPosition,
            Order = 0,
            Publisher = b.Publisher,
            Language = b.Language,
            Genres = EF.Property<List<string>>(b, nameof(Book.GenreNames)).Select(g => g.ToLower()),
            ReleaseDate = b.ReleaseDate,
            Year = b.ReleaseDate != null ? b.ReleaseDate.Value.Year : (int?)null,
            ContentRating = b.ContentRating ?? b.Library.DefaultAgeRating,
            DurationSeconds = b.LengthSeconds != null ? (int?)(int)b.LengthSeconds.Value : null,
            PageCount = b.PageCount,
            AddedAt = b.AddedAt,
            LibraryId = b.LibraryId,
            AudienceRating = b.ThirdPartyRating1,
            MyRating = _context.UserMediaRatings.Where(r => r.ProfileId == profileId && r.MediaItemId == b.Id).Select(r => (decimal?)r.Rating).FirstOrDefault(),
            IsFavorite = _context.ProfileFavorites.Any(f => f.ProfileId == profileId && f.MediaItemId == b.Id),
            IsFinished = states.Any(s => s.MediaItemId == b.Id && s.IsFinished),
            InProgress = states.Any(s => s.MediaItemId == b.Id && !s.IsFinished && s.Progress > 0),
            TimesFinished = states.Where(s => s.MediaItemId == b.Id).Select(s => s.TimesFinished).FirstOrDefault(),
            LastReadAt = states.Where(s => s.MediaItemId == b.Id).Select(s => s.LastReadAt).FirstOrDefault()
        });
    }

    private IQueryable<ReadingRow> ComicRows(PlaylistAccessFilter access, Guid profileId)
    {
        var states = _context.UserReadingStates.Where(s => s.ProfileId == profileId);
        return PlaylistVisibility.ReadingVisibleTo(_context, access).AsNoTracking().OfType<ComicIssue>().Select(i => new ReadingRow
        {
            ItemId = i.Id,
            Title = i.Title,
            Author = i.Writers,
            Narrator = null,
            SeriesName = i.ComicSeries.Title,
            SeriesNumber = i.SortNumber,
            Order = i.ReadingOrder,
            Publisher = i.Publisher ?? i.ComicSeries.Publisher,
            Language = null,
            StoryArcs = i.Topics.Where(t => t.ComicTopic.Kind == ComicTopicKind.StoryArc).Select(t => t.ComicTopic.Name.ToLower()),
            Characters = i.Topics.Where(t => t.ComicTopic.Kind == ComicTopicKind.Character).Select(t => t.ComicTopic.Name.ToLower()),
            ReleaseDate = i.ReleaseDate,
            Year = i.ReleaseDate != null ? i.ReleaseDate.Value.Year : (int?)null,
            ContentRating = i.ContentRating ?? i.ComicSeries.ContentRating ?? i.Library.DefaultAgeRating,
            DurationSeconds = null,
            PageCount = i.PageCount,
            AddedAt = i.AddedAt,
            LibraryId = i.LibraryId,
            AudienceRating = i.ThirdPartyRating1,
            MyRating = _context.UserMediaRatings.Where(r => r.ProfileId == profileId && r.MediaItemId == i.Id).Select(r => (decimal?)r.Rating).FirstOrDefault(),
            IsFavorite = _context.ProfileFavorites.Any(f => f.ProfileId == profileId && (f.MediaItemId == i.Id || f.MediaItemId == i.ComicSeriesId)),
            IsFinished = states.Any(s => s.MediaItemId == i.Id && s.IsFinished),
            InProgress = states.Any(s => s.MediaItemId == i.Id && !s.IsFinished && s.Progress > 0),
            TimesFinished = states.Where(s => s.MediaItemId == i.Id).Select(s => s.TimesFinished).FirstOrDefault(),
            LastReadAt = states.Where(s => s.MediaItemId == i.Id).Select(s => s.LastReadAt).FirstOrDefault()
        });
    }

    private static IOrderedQueryable<ReadingRow> ApplyReadingSort(IQueryable<ReadingRow> query, SmartPlaylistSortBy sortBy, SmartPlaylistSortDirection dir)
    {
        var desc = dir == SmartPlaylistSortDirection.Desc;
        return sortBy switch
        {
            SmartPlaylistSortBy.Random => query.OrderBy(r => EF.Functions.Random()),
            SmartPlaylistSortBy.Author => (desc ? query.OrderByDescending(r => r.Author ?? "") : query.OrderBy(r => r.Author ?? "")).ThenBy(r => r.SeriesName).ThenBy(r => r.SeriesNumber).ThenBy(r => r.Title),
            SmartPlaylistSortBy.Series => (desc ? query.OrderByDescending(r => r.SeriesName ?? r.Title) : query.OrderBy(r => r.SeriesName ?? r.Title)).ThenBy(r => r.Order).ThenBy(r => r.SeriesNumber).ThenBy(r => r.Title),
            SmartPlaylistSortBy.Year => desc ? query.OrderByDescending(r => r.ReleaseDate.HasValue).ThenByDescending(r => r.ReleaseDate).ThenBy(r => r.ItemId) : query.OrderByDescending(r => r.ReleaseDate.HasValue).ThenBy(r => r.ReleaseDate).ThenBy(r => r.ItemId),
            SmartPlaylistSortBy.DateAdded => desc ? query.OrderByDescending(r => r.AddedAt).ThenBy(r => r.ItemId) : query.OrderBy(r => r.AddedAt).ThenBy(r => r.ItemId),
            SmartPlaylistSortBy.LastPlayedAt => desc ? query.OrderByDescending(r => r.LastReadAt.HasValue).ThenByDescending(r => r.LastReadAt).ThenBy(r => r.ItemId) : query.OrderBy(r => r.LastReadAt).ThenBy(r => r.ItemId),
            SmartPlaylistSortBy.PlayCount => desc ? query.OrderByDescending(r => r.TimesFinished).ThenBy(r => r.ItemId) : query.OrderBy(r => r.TimesFinished).ThenBy(r => r.ItemId),
            SmartPlaylistSortBy.DurationSeconds => desc ? query.OrderByDescending(r => r.DurationSeconds ?? r.PageCount ?? 0).ThenBy(r => r.ItemId) : query.OrderBy(r => r.DurationSeconds ?? r.PageCount ?? 0).ThenBy(r => r.ItemId),
            _ => desc ? query.OrderByDescending(r => r.Title).ThenBy(r => r.ItemId) : query.OrderBy(r => r.Title).ThenBy(r => r.ItemId)
        };
    }

    private static FieldAccess? ReadingFieldAccessor(ParameterExpression p, SmartPlaylistField field) => field switch
    {
        SmartPlaylistField.Title => Reading(p, nameof(ReadingRow.Title), FieldAccess.Kind.String),
        SmartPlaylistField.Author => Reading(p, nameof(ReadingRow.Author), FieldAccess.Kind.String),
        SmartPlaylistField.Narrator => Reading(p, nameof(ReadingRow.Narrator), FieldAccess.Kind.String),
        SmartPlaylistField.Series => Reading(p, nameof(ReadingRow.SeriesName), FieldAccess.Kind.String),
        SmartPlaylistField.SeriesNumber => Reading(p, nameof(ReadingRow.SeriesNumber), FieldAccess.Kind.Decimal),
        SmartPlaylistField.Publisher => Reading(p, nameof(ReadingRow.Publisher), FieldAccess.Kind.String),
        SmartPlaylistField.Language => Reading(p, nameof(ReadingRow.Language), FieldAccess.Kind.String),
        SmartPlaylistField.Genre => Reading(p, nameof(ReadingRow.Genres), FieldAccess.Kind.StringCollection),
        SmartPlaylistField.StoryArc => Reading(p, nameof(ReadingRow.StoryArcs), FieldAccess.Kind.StringCollection),
        SmartPlaylistField.Character => Reading(p, nameof(ReadingRow.Characters), FieldAccess.Kind.StringCollection),
        SmartPlaylistField.ContentRating => Reading(p, nameof(ReadingRow.ContentRating), FieldAccess.Kind.String),
        SmartPlaylistField.Year or SmartPlaylistField.ReleaseYear => Reading(p, nameof(ReadingRow.Year), FieldAccess.Kind.Int),
        SmartPlaylistField.DurationSeconds => Reading(p, nameof(ReadingRow.DurationSeconds), FieldAccess.Kind.Int),
        SmartPlaylistField.PageCount => Reading(p, nameof(ReadingRow.PageCount), FieldAccess.Kind.Int),
        SmartPlaylistField.PlayCount => Reading(p, nameof(ReadingRow.TimesFinished), FieldAccess.Kind.Int),
        SmartPlaylistField.LastPlayedAt => Reading(p, nameof(ReadingRow.LastReadAt), FieldAccess.Kind.Date),
        SmartPlaylistField.DateAdded => Reading(p, nameof(ReadingRow.AddedAt), FieldAccess.Kind.Date),
        SmartPlaylistField.IsFinished => Reading(p, nameof(ReadingRow.IsFinished), FieldAccess.Kind.Bool),
        SmartPlaylistField.InProgress => Reading(p, nameof(ReadingRow.InProgress), FieldAccess.Kind.Bool),
        SmartPlaylistField.IsFavorite => Reading(p, nameof(ReadingRow.IsFavorite), FieldAccess.Kind.Bool),
        SmartPlaylistField.MyRating => Reading(p, nameof(ReadingRow.MyRating), FieldAccess.Kind.Decimal),
        SmartPlaylistField.AudienceRating => Reading(p, nameof(ReadingRow.AudienceRating), FieldAccess.Kind.Decimal),
        SmartPlaylistField.LibraryId => Reading(p, nameof(ReadingRow.LibraryId), FieldAccess.Kind.Guid),
        _ => null
    };

    private static FieldAccess Reading(ParameterExpression row, string name, FieldAccess.Kind kind)
    {
        var member = Expression.Property(row, name);
        return new FieldAccess { Member = member, FieldKind = kind, CollectionMember = kind == FieldAccess.Kind.StringCollection ? member : null };
    }

    private sealed class ReadingRow
    {
        public Guid ItemId { get; init; }
        public string Title { get; init; } = string.Empty;
        public string? Author { get; init; }
        public string? Narrator { get; init; }
        public string? SeriesName { get; init; }
        public decimal? SeriesNumber { get; init; }
        public int Order { get; init; }
        public string? Publisher { get; init; }
        public string? Language { get; init; }
        public IEnumerable<string> Genres { get; init; } = [];
        public IEnumerable<string> StoryArcs { get; init; } = [];
        public IEnumerable<string> Characters { get; init; } = [];
        public DateOnly? ReleaseDate { get; init; }
        public int? Year { get; init; }
        public string? ContentRating { get; init; }
        public int? DurationSeconds { get; init; }
        public int? PageCount { get; init; }
        public DateTime AddedAt { get; init; }
        public Guid LibraryId { get; init; }
        public decimal? AudienceRating { get; init; }
        public decimal? MyRating { get; init; }
        public bool IsFavorite { get; init; }
        public bool IsFinished { get; init; }
        public bool InProgress { get; init; }
        public int TimesFinished { get; init; }
        public DateTime? LastReadAt { get; init; }
    }
}
