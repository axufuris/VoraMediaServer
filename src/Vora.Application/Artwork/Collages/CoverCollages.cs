using Microsoft.Extensions.DependencyInjection;

namespace Vora.Application.Artwork.Collages;

public interface ICoverCollageRepository
{
    Task<CoverCollage?> GetAsync(IReadOnlyList<Guid> mediaItemIds, CancellationToken cancellationToken = default);
}

public interface ICoverCollages
{
    Task<CoverCollage?> FindAsync(string? address, CancellationToken cancellationToken = default);
}

public sealed class CoverCollages(IServiceScopeFactory scopes) : ICoverCollages
{
    public async Task<CoverCollage?> FindAsync(string? address, CancellationToken cancellationToken = default)
    {
        if (!CoverCollageAddress.TryParse(address, out var mediaItemIds)) return null;

        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICoverCollageRepository>().GetAsync(mediaItemIds, cancellationToken);
    }
}
