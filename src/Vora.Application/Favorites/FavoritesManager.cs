using Vora.Application.Analysis;
using Vora.Application.Media;

namespace Vora.Application.Favorites;

public enum FavoriteKind
{
    Title,
    BookSeries,
    Person
}

public class FavoritesVM
{
    public List<Guid> Titles { get; set; } = [];
    public List<Guid> Series { get; set; } = [];
    public List<Guid> People { get; set; } = [];
}

public interface IFavoriteRepository
{
    Task<FavoritesVM> GetAsync(Guid profileId, CancellationToken cancellationToken = default);
    Task<bool> CanOpenAsync(FavoriteKind kind, Guid id, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<bool> AddAsync(Guid profileId, FavoriteKind kind, Guid id, CancellationToken cancellationToken = default);
    Task<bool> RemoveAsync(Guid profileId, FavoriteKind kind, Guid id, CancellationToken cancellationToken = default);
}

public interface IFavoritesManager
{
    Task<FavoritesVM> GetAsync(Guid profileId, CancellationToken cancellationToken = default);
    Task<bool> AddAsync(Guid profileId, FavoriteKind kind, Guid id, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task RemoveAsync(Guid profileId, FavoriteKind kind, Guid id, CancellationToken cancellationToken = default);
}

public sealed class FavoritesManager(IFavoriteRepository favorites, IClientNotifier notifier) : IFavoritesManager
{
    public Task<FavoritesVM> GetAsync(Guid profileId, CancellationToken cancellationToken = default) => favorites.GetAsync(profileId, cancellationToken);

    public async Task<bool> AddAsync(Guid profileId, FavoriteKind kind, Guid id, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (!await favorites.CanOpenAsync(kind, id, access, cancellationToken)) return false;
        if (await favorites.AddAsync(profileId, kind, id, cancellationToken)) await notifier.NotifyFavoritesChangedAsync(profileId);
        return true;
    }

    public async Task RemoveAsync(Guid profileId, FavoriteKind kind, Guid id, CancellationToken cancellationToken = default)
    {
        if (await favorites.RemoveAsync(profileId, kind, id, cancellationToken)) await notifier.NotifyFavoritesChangedAsync(profileId);
    }
}
