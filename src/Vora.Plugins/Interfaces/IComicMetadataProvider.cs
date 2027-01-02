using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IComicMetadataProvider : IVoraPlugin
{
    CatalogCredit Credit { get; }
    Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default);
    Task<CatalogAnswer<ComicSeriesMetadata>> FindSeriesAsync(ComicSeriesQuery query, CancellationToken cancellationToken = default);
    Task<CatalogAnswer<IReadOnlyList<ComicSeriesMetadata>>> SearchSeriesAsync(ComicSeriesQuery query, CancellationToken cancellationToken = default);
    Task<CatalogAnswer<IReadOnlyList<ComicIssueSummary>>> GetSeriesIssuesAsync(string seriesProviderId, CancellationToken cancellationToken = default);
    Task<CatalogAnswer<ComicIssueMetadata>> FindIssueAsync(ComicIssueQuery query, CancellationToken cancellationToken = default);
    int PicturesPerRequest => 0;
    Task<CatalogAnswer<IReadOnlyList<ComicPicture>>> GetPicturesAsync(ComicPictureKind kind, IReadOnlyList<string> providerIds, CancellationToken cancellationToken = default) =>
        Task.FromResult(CatalogAnswer<IReadOnlyList<ComicPicture>>.NotFound());
}
