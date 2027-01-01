using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IBookSeriesProvider : IVoraPlugin
{
    /// <summary>The line to show wherever this source's details are, for a source whose terms require one.</summary>
    CatalogCredit? Credit => null;

    Task<CatalogAnswer<BookSeriesFacts>> FindSeriesAsync(string name, string author, CancellationToken cancellationToken = default);
}
