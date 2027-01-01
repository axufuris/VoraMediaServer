using Microsoft.Extensions.Logging;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Dictionary;

public enum DictionaryOutcome
{
    Found,
    NotFound,
    NotAWord,
    Unavailable
}

public sealed record DictionaryResult(DictionaryOutcome Outcome, DictionaryEntryVM? Entry = null);

public interface IDictionaryManager
{
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);
    Task<DictionaryResult> LookUpAsync(string? text, string? language, CancellationToken cancellationToken = default);
}

public sealed class DictionaryManager(IEnumerable<IDictionaryProvider> providers, ISystemSettingsRepository settings, DictionaryCache cache, ILogger<DictionaryManager> logger) : IDictionaryManager
{
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(10);

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) => (await UsableAsync(cancellationToken)).Count > 0;

    public async Task<DictionaryResult> LookUpAsync(string? text, string? language, CancellationToken cancellationToken = default)
    {
        if (DictionaryWords.Clean(text) is not { } word) return new DictionaryResult(DictionaryOutcome.NotAWord);
        var code = DictionaryWords.LanguageCode(language);
        var usable = await UsableAsync(cancellationToken);
        var missed = usable.Count == 0;
        foreach (var provider in usable)
        {
            if (!cache.TryGet(provider.Id, word, code, out var entry))
            {
                var answer = await AskAsync(provider, word, code, cancellationToken);
                if (answer.Status == CatalogStatus.Unavailable)
                {
                    missed = true;
                    continue;
                }
                entry = answer.Value;
                if (entry is not { IsWhole: false }) cache.Keep(provider.Id, word, code, entry);
            }
            if (entry != null) return new DictionaryResult(DictionaryOutcome.Found, DictionaryEntryVM.From(entry, provider.Credit));
        }
        return new DictionaryResult(missed ? DictionaryOutcome.Unavailable : DictionaryOutcome.NotFound);
    }

    private async Task<CatalogAnswer<DictionaryEntry>> AskAsync(IDictionaryProvider provider, string word, string language, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(LongestWait);
        try
        {
            return await provider.LookUpAsync(word, language, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return CatalogAnswer<DictionaryEntry>.Unavailable(CatalogProblem.Unreachable);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "{Dictionary} failed while looking up a word", provider.Name);
            return CatalogAnswer<DictionaryEntry>.Unavailable(CatalogProblem.Unreachable);
        }
    }

    private async Task<List<IDictionaryProvider>> UsableAsync(CancellationToken cancellationToken)
    {
        var usable = new List<IDictionaryProvider>();
        foreach (var provider in providers)
        {
            if (await settings.IsPluginOnAsync(provider.Id) && await provider.IsConfiguredAsync(cancellationToken)) usable.Add(provider);
        }
        return usable;
    }
}
