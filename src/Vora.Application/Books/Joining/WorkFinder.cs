using Microsoft.Extensions.Logging;
using Vora.Application.Books.Details;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Books.Joining;

public sealed record BookToName(Guid Id, string Title, string Author);

public interface IWorkRepository
{
    Task<IReadOnlyList<BookToName>> GetWithoutOtherHalfAsync(string providerId, DateTime askAgainBefore, int most, CancellationToken cancellationToken = default);
    Task SaveAsync(Guid bookId, string providerId, string? workId, CancellationToken cancellationToken = default);
}

public interface IWorkFinder
{
    Task<int> FindAsync(CancellationToken cancellationToken = default);
}

public sealed class WorkFinder(IWorkRepository books, IEnumerable<IBookWorkProvider> providers, ISystemSettingsRepository settings, ILogger<WorkFinder> logger) : IWorkFinder
{
    public const int MostAtOnce = 200;

    public async Task<int> FindAsync(CancellationToken cancellationToken = default)
    {
        var found = 0;
        foreach (var provider in providers)
        {
            if (!await settings.IsPluginOnAsync(provider.Id)) continue;
            foreach (var book in await books.GetWithoutOtherHalfAsync(provider.Id, DateTime.UtcNow - CatalogTimes.AskAgainAfter, MostAtOnce, cancellationToken))
            {
                var answer = await AskAsync(provider, book, cancellationToken);
                if (answer.Status == CatalogStatus.Unavailable)
                {
                    logger.LogInformation("{Source} can't be asked right now which books are one under two titles: {Problem}.", provider.Name, answer.Problem);
                    break;
                }
                await books.SaveAsync(book.Id, provider.Id, answer.Value?.Id, cancellationToken);
                if (answer.Value != null) found++;
            }
        }
        return found;
    }

    private async Task<CatalogAnswer<BookWorkFacts>> AskAsync(IBookWorkProvider provider, BookToName book, CancellationToken cancellationToken)
    {
        try
        {
            return await provider.FindWorkAsync(book.Title, book.Author, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "{Source} failed while looking up a book.", provider.Name);
            return CatalogAnswer<BookWorkFacts>.Unavailable(CatalogProblem.Unreachable);
        }
    }
}
