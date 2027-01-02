using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IBookWorkProvider : IVoraPlugin
{
    /// <summary>The source's id of the work, the same for every title it was published under.</summary>
    Task<CatalogAnswer<BookWorkFacts>> FindWorkAsync(string title, string author, CancellationToken cancellationToken = default);
}
