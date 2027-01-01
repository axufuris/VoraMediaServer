using Microsoft.Extensions.DependencyInjection;

namespace Vora.Application.Artwork.Drawn;

public interface IDrawnCoverRepository
{
    Task<DrawnCover?> GetAsync(Guid mediaItemId, CancellationToken cancellationToken = default);
}

public interface IDrawnCovers
{
    Task<DrawnCover?> FindAsync(string? address, CancellationToken cancellationToken = default);
}

public sealed class DrawnCovers(IServiceScopeFactory scopes) : IDrawnCovers
{
    public async Task<DrawnCover?> FindAsync(string? address, CancellationToken cancellationToken = default)
    {
        if (!DrawnCoverAddress.TryParse(address, out var mediaItemId)) return null;

        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDrawnCoverRepository>().GetAsync(mediaItemId, cancellationToken);
    }
}
