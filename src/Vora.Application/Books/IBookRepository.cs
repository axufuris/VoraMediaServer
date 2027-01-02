using Vora.Application.Books.ViewModels;
using Vora.Application.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Books;

public sealed record BookFacts(Guid Id, Guid? WorkId, double LengthSeconds, double? CreditsStartSeconds, BookFormat Format = BookFormat.Audiobook, bool IsProtected = false);

public sealed record BookFile(string Path, double DurationSeconds, string? Codec, Guid Id = default);

public interface IBookRepository
{
    Task<BookPageVM> ListAsync(BookListQuery query, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<BookListItemVM>> SearchAsync(string text, BookFormat format, Guid? profileId, MediaAccessFilter access, int limit, CancellationToken cancellationToken = default);
    Task<List<BookListItemVM>> GetItemsAsync(IReadOnlyCollection<Guid> bookIds, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<BookDetailsVM?> GetDetailsAsync(Guid bookId, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<BookSeriesVM>> ListSeriesAsync(Guid? libraryId, BookFormat? format, Guid? profileId, MediaAccessFilter access, Guid? favoritesOf = null, CancellationToken cancellationToken = default);
    Task<List<BookPersonVM>> ListPeopleAsync(Guid? libraryId, BookPersonRole role, BookFormat? format, MediaAccessFilter access, Guid? favoritesOf = null, CancellationToken cancellationToken = default);
    Task<BookPersonDetailsVM?> GetPersonAsync(Guid personId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ContinueListeningBookVM>> GetUnfinishedAsync(Guid profileId, MediaAccessFilter access, int limit, CancellationToken cancellationToken = default);
    Task<List<ContinueReadingBookVM>> GetUnreadAsync(Guid profileId, MediaAccessFilter access, int limit, CancellationToken cancellationToken = default);
    Task<BookFacts?> GetFactsAsync(Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<Guid>?> GetIdsToMarkAsync(Guid profileId, Guid seriesId, bool finished, BookFormat? format, Guid? throughBookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<BookFile>> GetFilesAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task<ReadingHistoryPageVM> GetHistoryAsync(Guid profileId, BookFormat? format, MediaAccessFilter access, int skip, int take, CancellationToken cancellationToken = default);
}

public interface IReadingStateRepository
{
    Task<UserReadingState?> GetStateAsync(Guid profileId, Guid bookId, CancellationToken cancellationToken = default);
    Task<List<UserReadingState>> GetStatesAsync(Guid profileId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default);
    Task<List<UserReadingState>> GetEditionStatesAsync(Guid profileId, BookFacts book, CancellationToken cancellationToken = default);
    Task<bool> SharesMarksAsync(Guid profileId, CancellationToken cancellationToken = default);
    Task<List<Guid>> GetOtherEditionIdsAsync(BookFacts book, CancellationToken cancellationToken = default);
    Task<ReadingHistoryEntry?> GetOpenHistoryAsync(Guid profileId, Guid bookId, CancellationToken cancellationToken = default);
    Task CloseHistoryAsync(Guid profileId, IReadOnlyCollection<Guid> itemIds, DateTime finishedAt, CancellationToken cancellationToken = default);
    void Add(UserReadingState state);
    void Add(ReadingHistoryEntry entry);
    void Discard();
    Task<int> CountReadersSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken = default);
    Task<bool> TrySaveAsync(CancellationToken cancellationToken = default);
    Task<int> RemoveHistoryAsync(Guid profileId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);
    Task<List<BookmarkVM>> GetBookmarksAsync(Guid profileId, Guid bookId, CancellationToken cancellationToken = default);
    Task<Guid> AddBookmarkAsync(Guid profileId, Guid bookId, double positionSeconds, string? note, CancellationToken cancellationToken = default);
    Task<bool> UpdateBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, string? note, CancellationToken cancellationToken = default);
    Task<bool> RemoveBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, CancellationToken cancellationToken = default);
}
