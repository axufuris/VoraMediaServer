using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Vora.Application.Auth;
using Vora.Application.Integrations;
using Vora.Application.Logging;
using Vora.Application.Settings;
using Vora.Domain.Entities.ReaderApps;

namespace Vora.Application.ReaderApps;

public interface IReaderAppKeyManager
{
    Task<bool> IsOnAsync();
    Task<List<ReaderAppKeyVM>> GetKeysAsync(Guid profileId, CancellationToken cancellationToken = default);
    Task<IntegrationResult<CreatedReaderAppKeyVM>> CreateAsync(Guid profileId, string? name, CancellationToken cancellationToken = default);
    Task<bool> RemoveAsync(Guid profileId, Guid keyId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Claim>?> AuthenticateAsync(string digest, string? clientAddress, CancellationToken cancellationToken = default);
}

public sealed class ReaderAppKeyManager(
    IReaderAppRepository repository,
    ISystemSettingsRepository settings,
    IMemoryCache cache,
    TimeProvider clock,
    ILogger<ReaderAppKeyManager> logger) : IReaderAppKeyManager
{
    public const int MaxNameLength = 64;
    public const int MaxKeys = 20;
    public const string KeyNameClaim = "readerAppName";

    private static readonly TimeSpan UseRecordedEvery = TimeSpan.FromMinutes(1);

    public async Task<bool> IsOnAsync() => (await settings.GetSettingsAsync()).EnableReaderApps;

    public async Task<List<ReaderAppKeyVM>> GetKeysAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        (await repository.GetKeysAsync(profileId, cancellationToken)).Select(ReaderAppKeyVM.From).ToList();

    public async Task<IntegrationResult<CreatedReaderAppKeyVM>> CreateAsync(Guid profileId, string? name, CancellationToken cancellationToken = default)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0) return IntegrationResult<CreatedReaderAppKeyVM>.Invalid("Give the key a name, such as the app or device it is for.");
        if (trimmed.Length > MaxNameLength) return IntegrationResult<CreatedReaderAppKeyVM>.Invalid($"A key's name can be at most {MaxNameLength} characters.");
        if ((await repository.GetKeysAsync(profileId, cancellationToken)).Count >= MaxKeys)
        {
            return IntegrationResult<CreatedReaderAppKeyVM>.Invalid($"A profile can have at most {MaxKeys} keys. Remove one you no longer use.");
        }

        var secret = ReaderAppKeyFormat.NewKey();
        var key = new ReaderAppKey
        {
            ProfileId = profileId,
            Name = trimmed,
            Prefix = ReaderAppKeyFormat.PrefixOf(secret),
            KeyHash = ReaderAppKeyFormat.HashOfDigest(ReaderAppKeyFormat.DigestOf(secret)),
            CreatedAt = clock.GetUtcNow().UtcDateTime
        };
        await repository.AddKeyAsync(key, cancellationToken);
        logger.LogInformation("Reader app key {Name} ({Prefix}…) was created.", LogValue.SingleLine(key.Name), key.Prefix);
        return IntegrationResult<CreatedReaderAppKeyVM>.Ok(new CreatedReaderAppKeyVM { Key = ReaderAppKeyVM.From(key), Secret = secret });
    }

    public async Task<bool> RemoveAsync(Guid profileId, Guid keyId, CancellationToken cancellationToken = default)
    {
        var removed = await repository.RemoveKeyAsync(profileId, keyId, cancellationToken);
        if (removed) logger.LogInformation("Reader app key {KeyId} was removed.", keyId);
        return removed;
    }

    public async Task<IReadOnlyList<Claim>?> AuthenticateAsync(string digest, string? clientAddress, CancellationToken cancellationToken = default)
    {
        if (!ReaderAppKeyFormat.IsDigest(digest)) return null;
        if (await repository.GetKeyByHashAsync(ReaderAppKeyFormat.HashOfDigest(digest), cancellationToken) is not { Profile: { User: { DisabledAt: null } account } profile } key) return null;

        await RecordUseAsync(key, clientAddress, cancellationToken);
        var claims = ProfileAccessClaims.For(account, profile);
        claims.Add(new Claim("isAdmin", false.ToString()));
        claims.Add(new Claim(KeyNameClaim, key.Name));
        return claims;
    }

    private async Task RecordUseAsync(ReaderAppKey key, string? clientAddress, CancellationToken cancellationToken)
    {
        var marker = "reader-app-key-used:" + key.Id;
        if (cache.TryGetValue(marker, out string? lastFrom) && lastFrom == clientAddress) return;

        cache.Set(marker, clientAddress, UseRecordedEvery);
        try
        {
            await repository.MarkKeyUsedAsync(key.Id, clock.GetUtcNow().UtcDateTime, clientAddress, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Couldn't record the use of reader app key {KeyId}.", key.Id);
        }
    }
}

public class ReaderAppKeyVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public string? LastUsedFrom { get; set; }

    public static ReaderAppKeyVM From(ReaderAppKey key) => new()
    {
        Id = key.Id,
        Name = key.Name,
        Prefix = key.Prefix,
        CreatedAt = key.CreatedAt,
        LastUsedAt = key.LastUsedAt,
        LastUsedFrom = key.LastUsedFrom
    };
}

public class CreatedReaderAppKeyVM
{
    public ReaderAppKeyVM Key { get; set; } = new();
    public string Secret { get; set; } = string.Empty;
}

public class ReaderAppsVM
{
    public string CatalogPath { get; set; } = string.Empty;
    public string SyncPath { get; set; } = string.Empty;
    public bool CanDownload { get; set; }
    public List<ReaderAppKeyVM> Keys { get; set; } = [];
}
