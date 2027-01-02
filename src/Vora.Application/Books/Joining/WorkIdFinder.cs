using Microsoft.Extensions.Logging;
using Vora.Application.Requests;
using Vora.Plugins;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Books.Joining;

public sealed record BookFilesToFind(Guid BookId, IReadOnlyList<(string Path, long? SizeBytes)> Files, bool WasAsked);

public interface IWorkIdRepository
{
    Task<List<BookFilesToFind>> GetWithoutIdsAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(IReadOnlyDictionary<Guid, List<string>> workIds, CancellationToken cancellationToken = default);
}

public interface IWorkIdFinder
{
    Task FindAsync(CancellationToken cancellationToken = default);
}

public sealed class WorkIdFinder(IWorkIdRepository books, IRequestRepository requests, IEnumerable<IVoraPlugin> plugins, ILogger<WorkIdFinder> logger) : IWorkIdFinder
{
    public async Task FindAsync(CancellationToken cancellationToken = default)
    {
        var servers = (await requests.GetAllServersAsync())
            .Where(server => server.IsEnabled)
            .Select(server => (Server: server, Plugin: plugins.OfType<IReadingRequestProvider>().FirstOrDefault(plugin => plugin.Id == server.ProviderId)))
            .Where(asked => asked.Plugin?.SupportedLibraryKinds.Contains(LibraryKind.EBook) == true)
            .ToList();
        if (servers.Count == 0) return;

        var wanted = await books.GetWithoutIdsAsync(cancellationToken);
        if (wanted.All(book => book.WasAsked)) return;

        var known = new List<ServerBookFile>();
        foreach (var (server, plugin) in servers)
        {
            if (plugin == null) continue;
            var answer = await plugin.GetBookFilesAsync(RequestServerConnection.To(server.Hostname, server.Port, server.UseSsl, server.UrlBase, server.ApiKey), cancellationToken);
            if (answer.Value == null)
            {
                logger.LogInformation("{Server} gave no list of its books, so books are matched without it this time: {Problem}.", plugin.Name, answer.Problem);
                return;
            }
            known.AddRange(answer.Value);
        }

        var found = Match(wanted, known);
        await books.SaveAsync(wanted.Where(book => !book.WasAsked || found.ContainsKey(book.BookId)).ToDictionary(book => book.BookId, book => found.GetValueOrDefault(book.BookId) ?? []), cancellationToken);
        if (found.Count > 0) logger.LogInformation("Found the work ids of {Count} books on the connected request servers.", found.Count);
    }

    private static Dictionary<Guid, List<string>> Match(IEnumerable<BookFilesToFind> wanted, IEnumerable<ServerBookFile> known)
    {
        var byName = known.ToLookup(file => NameOf(file.Path));
        var found = new Dictionary<Guid, List<string>>();
        foreach (var book in wanted)
        {
            var matches = book.Files
                .SelectMany(file => byName[NameOf(file.Path)].Where(other => file.SizeBytes == null || other.SizeBytes == null || file.SizeBytes == other.SizeBytes))
                .Select(file => file.WorkIds)
                .ToList();
            if (matches.Count == 0 || matches.Any(ids => WorkIdSources.Differ(ids, matches[0]))) continue;
            found[book.BookId] = matches.SelectMany(ids => ids).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        return found;
    }

    private static string NameOf(string path) =>
        string.Join('/', path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).TakeLast(2)).ToLowerInvariant();
}
