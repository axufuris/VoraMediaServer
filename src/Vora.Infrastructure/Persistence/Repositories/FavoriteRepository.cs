using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vora.Application.Favorites;
using Vora.Application.Media;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class FavoriteRepository(VoraDbContext context) : IFavoriteRepository
{
    public async Task<FavoritesVM> GetAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        var rows = await context.ProfileFavorites
            .AsNoTracking()
            .Where(f => f.ProfileId == profileId)
            .OrderByDescending(f => f.AddedAt)
            .Select(f => new { f.MediaItemId, f.BookSeriesId, f.ActorId })
            .ToListAsync(cancellationToken);
        return new FavoritesVM
        {
            Titles = rows.Select(r => r.MediaItemId).OfType<Guid>().ToList(),
            Series = rows.Select(r => r.BookSeriesId).OfType<Guid>().ToList(),
            People = rows.Select(r => r.ActorId).OfType<Guid>().ToList()
        };
    }

    public Task<bool> CanOpenAsync(FavoriteKind kind, Guid id, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var openable = context.MediaItems.AsNoTracking().Where(MediaAccessRules.Openable(access)).Where(m => m is Book || m is ComicIssue || m is ComicSeries);
        return kind switch
        {
            FavoriteKind.Title => openable.AnyAsync(m => m.Id == id, cancellationToken),
            FavoriteKind.BookSeries => openable.OfType<Book>().AnyAsync(b => b.SeriesId == id, cancellationToken),
            _ => context.MediaCastMembers.AnyAsync(c => c.ActorId == id && openable.Any(m => m.Id == c.MediaItemId), cancellationToken)
        };
    }

    public async Task<bool> AddAsync(Guid profileId, FavoriteKind kind, Guid id, CancellationToken cancellationToken = default)
    {
        if (await Mine(profileId, kind, id).AnyAsync(cancellationToken)) return false;
        var favorite = new ProfileFavorite
        {
            ProfileId = profileId,
            MediaItemId = kind == FavoriteKind.Title ? id : null,
            BookSeriesId = kind == FavoriteKind.BookSeries ? id : null,
            ActorId = kind == FavoriteKind.Person ? id : null
        };
        context.ProfileFavorites.Add(favorite);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            context.Entry(favorite).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<bool> RemoveAsync(Guid profileId, FavoriteKind kind, Guid id, CancellationToken cancellationToken = default) =>
        await Mine(profileId, kind, id).ExecuteDeleteAsync(cancellationToken) > 0;

    private IQueryable<ProfileFavorite> Mine(Guid profileId, FavoriteKind kind, Guid id)
    {
        Expression<Func<ProfileFavorite, bool>> target = kind switch
        {
            FavoriteKind.Title => f => f.MediaItemId == id,
            FavoriteKind.BookSeries => f => f.BookSeriesId == id,
            _ => f => f.ActorId == id
        };
        return context.ProfileFavorites.Where(f => f.ProfileId == profileId).Where(target);
    }
}
