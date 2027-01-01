using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IDictionaryProvider : IVoraPlugin
{
    CatalogCredit Credit { get; }
    Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default);
    Task<CatalogAnswer<DictionaryEntry>> LookUpAsync(string word, string language, CancellationToken cancellationToken = default);
}
