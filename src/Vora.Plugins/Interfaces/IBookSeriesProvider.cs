using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IBookSeriesProvider : IVoraPlugin
{
    CatalogCredit Credit { get; }
    Task<CatalogAnswer<BookSeriesFacts>> FindSeriesAsync(string name, string author, CancellationToken cancellationToken = default);
}
