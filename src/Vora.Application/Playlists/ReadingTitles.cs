using Vora.Application.Books;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;
using Vora.Domain.Entities.Playlists;

namespace Vora.Application.Playlists;

public sealed record LoadedReadingTitles(IReadOnlyDictionary<Guid, BookListItemVM> Books, IReadOnlyDictionary<Guid, ComicIssueListItemVM> ComicIssues);

public interface IReadingTitles
{
    Task<LoadedReadingTitles> LoadAsync(IReadOnlyCollection<Guid> ids, PlaylistMediaType type, Guid profileId, MediaAccessFilter access);
    Task StartOverAsync(Guid id, PlaylistMediaType type, Guid profileId, MediaAccessFilter access);
}

public class ReadingTitles(IBookRepository books, IComicRepository comics, IReadingManager bookReading, IComicReadingManager comicReading) : IReadingTitles
{
    public async Task<LoadedReadingTitles> LoadAsync(IReadOnlyCollection<Guid> ids, PlaylistMediaType type, Guid profileId, MediaAccessFilter access)
    {
        var wanted = ids.Distinct().ToList();
        var foundBooks = wanted.Count > 0 && type is PlaylistMediaType.Books or PlaylistMediaType.Audiobooks ? await books.GetItemsAsync(wanted, profileId, access) : [];
        var foundIssues = wanted.Count > 0 && type == PlaylistMediaType.Comics ? await comics.GetIssueItemsAsync(wanted, profileId, access) : [];
        return new LoadedReadingTitles(foundBooks.ToDictionary(b => b.Id), foundIssues.ToDictionary(i => i.Id));
    }

    public Task StartOverAsync(Guid id, PlaylistMediaType type, Guid profileId, MediaAccessFilter access) => type == PlaylistMediaType.Comics
        ? comicReading.StartOverAsync(profileId, id, access)
        : bookReading.StartOverAsync(profileId, id, access);
}
