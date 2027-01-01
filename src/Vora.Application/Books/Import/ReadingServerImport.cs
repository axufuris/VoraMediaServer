using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Vora.Application.Media;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Books.Import;

public class ReadingServerImportRequest
{
    public string Key { get; set; } = string.Empty;
    public bool ReplaceRatings { get; set; }
    public bool ReadAgain { get; set; }
}

public sealed record ReadingServerImportResult(ReadingImportVM? Import, string? WhyNot);

public interface IReadingServerImport
{
    Task<List<ReadingServerVM>> GetServersAsync(CancellationToken cancellationToken = default);
    Task<ReadingServerImportResult?> RunAsync(Guid profileId, string serverId, ReadingServerImportRequest request, bool save, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public sealed class ReadingServerImport(IEnumerable<IReadingHistoryProvider> providers, ISystemSettingsRepository settings, IReadingImportManager imports, IMemoryCache cache) : IReadingServerImport
{
    private static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(10);

    public async Task<List<ReadingServerVM>> GetServersAsync(CancellationToken cancellationToken = default)
    {
        var servers = new List<ReadingServerVM>();
        foreach (var provider in providers.OrderBy(provider => provider.Name, StringComparer.Ordinal))
        {
            if (await IsReadyAsync(provider)) servers.Add(new ReadingServerVM { Id = provider.Id, Name = provider.Name, WhereToFindTheKey = provider.WhereToFindTheKey });
        }
        return servers;
    }

    public async Task<ReadingServerImportResult?> RunAsync(Guid profileId, string serverId, ReadingServerImportRequest request, bool save, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (providers.FirstOrDefault(provider => provider.Id == serverId) is not { } provider || !await IsReadyAsync(provider)) return null;

        var kept = (typeof(ReadingServerImport), profileId, serverId, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Key))));
        if (request.ReadAgain || !cache.TryGetValue(kept, out ReadingHistory? history) || history == null)
        {
            var answer = await provider.ReadHistoryAsync(request.Key, cancellationToken);
            if (answer.Value == null) return new ReadingServerImportResult(null, answer.Message);
            history = answer.Value;
            cache.Set(kept, history, KeptFor);
        }
        var result = await imports.RunAsync(profileId, provider.Name, history, request.ReplaceRatings, save, access, cancellationToken);
        if (save) cache.Remove(kept);
        return new ReadingServerImportResult(result, null);
    }

    private async Task<bool> IsReadyAsync(IReadingHistoryProvider provider) => await settings.IsPluginOnAsync(provider.Id) && await provider.IsConfiguredAsync();
}
