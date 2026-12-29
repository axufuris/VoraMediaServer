using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Vora.Application.Auth;
using Vora.Application.Logging;
using Vora.Application.Users;
using Vora.Domain.Entities.Integrations;

namespace Vora.Application.Integrations;

public interface IApiKeyRepository
{
    Task<List<ApiKey>> GetAllAsync();

    Task<ApiKey?> GetAsync(Guid id);

    Task<ApiKey?> GetByHashAsync(string keyHash);

    Task AddAsync(ApiKey key);

    Task UpdateAsync(ApiKey key);

    Task<bool> ReplaceSecretAsync(Guid id, string prefix, string keyHash, DateTime? expiresAt);

    Task<bool> DeleteAsync(Guid id);

    Task MarkUsedAsync(Guid id, DateTime at, string? from);
}

public interface IApiKeyManager
{
    Task<List<ApiKeyVM>> GetKeysAsync();

    Task<IntegrationResult<CreatedApiKeyVM>> CreateAsync(SaveApiKeyRequest request);

    Task<IntegrationResult<ApiKeyVM>> UpdateAsync(Guid id, SaveApiKeyRequest request);

    Task<IntegrationResult<CreatedApiKeyVM>> ReplaceSecretAsync(Guid id, ReplaceApiKeyRequest? request = null);

    Task<bool> DeleteAsync(Guid id);

    Task<ApiKeyCheck> AuthenticateAsync(string presented, string? clientAddress);
}

public class ApiKeyManager(
    IApiKeyRepository keys,
    IUserRepository users,
    IMemoryCache cache,
    TimeProvider clock,
    ILogger<ApiKeyManager> logger) : IApiKeyManager
{
    public const int MaxNameLength = 128;
    public const int MaxNetworks = 32;

    public const string KeyIdClaim = "apiKeyId";
    public const string ScopeClaim = "apiScope";
    public const string KeyNameClaim = "apiKeyName";
    public const string ExpiredReplaceError = "This key has expired: give the new key an expiry date in the future.";
    public const string PastExpiryError = "The expiry date has to be in the future.";

    private static readonly TimeSpan UseRecordedEvery = TimeSpan.FromMinutes(1);

    public async Task<List<ApiKeyVM>> GetKeysAsync()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return (await keys.GetAllAsync())
            .OrderBy(k => k.Name, StringComparer.OrdinalIgnoreCase)
            .Select(k => ApiKeyVM.From(k, now))
            .ToList();
    }

    public async Task<IntegrationResult<CreatedApiKeyVM>> CreateAsync(SaveApiKeyRequest request)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var invalid = await ValidateAsync(request, now, requireFutureExpiry: true);
        if (invalid != null) return IntegrationResult<CreatedApiKeyVM>.Invalid(invalid);

        var secret = ApiKeyFormat.NewKey();
        var key = new ApiKey
        {
            Name = request.Name.Trim(),
            Prefix = ApiKeyFormat.PrefixOf(secret),
            KeyHash = ApiKeyFormat.Hash(secret),
            CreatedAt = now
        };
        Apply(key, request);
        await keys.AddAsync(key);

        var saved = await keys.GetAsync(key.Id) ?? key;
        logger.LogInformation("API key {Name} ({Prefix}…) was created with {Scopes}.", LogValue.SingleLine(key.Name), key.Prefix, string.Join(", ", key.Scopes));
        return IntegrationResult<CreatedApiKeyVM>.Ok(new CreatedApiKeyVM { Key = ApiKeyVM.From(saved, now), Secret = secret });
    }

    public async Task<IntegrationResult<ApiKeyVM>> UpdateAsync(Guid id, SaveApiKeyRequest request)
    {
        var key = await keys.GetAsync(id);
        if (key == null) return IntegrationResult<ApiKeyVM>.Missing();

        var now = clock.GetUtcNow().UtcDateTime;
        var expiryChanged = request.ExpiresAt != key.ExpiresAt;
        var invalid = await ValidateAsync(request, now, requireFutureExpiry: expiryChanged);
        if (invalid != null) return IntegrationResult<ApiKeyVM>.Invalid(invalid);

        key.Name = request.Name.Trim();
        Apply(key, request);
        await keys.UpdateAsync(key);

        var saved = await keys.GetAsync(id) ?? key;
        logger.LogInformation("API key {Name} ({Prefix}…) was changed: {Scopes}{Paused}.", LogValue.SingleLine(key.Name), key.Prefix, string.Join(", ", key.Scopes), key.IsEnabled ? string.Empty : ", paused");
        return IntegrationResult<ApiKeyVM>.Ok(ApiKeyVM.From(saved, now));
    }

    public async Task<IntegrationResult<CreatedApiKeyVM>> ReplaceSecretAsync(Guid id, ReplaceApiKeyRequest? request = null)
    {
        var key = await keys.GetAsync(id);
        if (key == null) return IntegrationResult<CreatedApiKeyVM>.Missing();

        var now = clock.GetUtcNow().UtcDateTime;
        var newExpiry = request?.ExpiresAt?.ToUniversalTime();
        if (newExpiry is { } future && future <= now) return IntegrationResult<CreatedApiKeyVM>.Invalid(PastExpiryError);
        if (newExpiry == null && key.ExpiresAt is { } expires && expires <= now) return IntegrationResult<CreatedApiKeyVM>.Invalid(ExpiredReplaceError);

        var secret = ApiKeyFormat.NewKey();
        var oldPrefix = key.Prefix;
        if (!await keys.ReplaceSecretAsync(id, ApiKeyFormat.PrefixOf(secret), ApiKeyFormat.Hash(secret), newExpiry)) return IntegrationResult<CreatedApiKeyVM>.Missing();

        var saved = await keys.GetAsync(id) ?? key;
        logger.LogInformation("API key {Name} ({OldPrefix}…) was replaced by {Prefix}…; the old key no longer works.", LogValue.SingleLine(key.Name), oldPrefix, ApiKeyFormat.PrefixOf(secret));
        return IntegrationResult<CreatedApiKeyVM>.Ok(new CreatedApiKeyVM { Key = ApiKeyVM.From(saved, now), Secret = secret });
    }

    public async Task<bool> DeleteAsync(Guid id)
    {
        var key = await keys.GetAsync(id);
        if (key == null) return false;

        var deleted = await keys.DeleteAsync(id);
        if (deleted)
        {
            logger.LogInformation("API key {Name} ({Prefix}…) was deleted.", LogValue.SingleLine(key.Name), key.Prefix);
        }
        return deleted;
    }

    public async Task<ApiKeyCheck> AuthenticateAsync(string presented, string? clientAddress)
    {
        if (!ApiKeyFormat.LooksLikeKey(presented)) return ApiKeyCheck.Refused(ApiKeyRefusal.Unknown);

        var key = await keys.GetByHashAsync(ApiKeyFormat.Hash(presented));
        if (key == null) return ApiKeyCheck.Refused(ApiKeyRefusal.Unknown);

        if (!key.IsEnabled) return ApiKeyCheck.Refused(ApiKeyRefusal.Paused, key.Name);

        var now = clock.GetUtcNow().UtcDateTime;
        if (key.ExpiresAt is { } expires && expires <= now) return ApiKeyCheck.Refused(ApiKeyRefusal.Expired, key.Name);

        if (!ApiKeyNetworks.Allows(key.AllowedNetworks, clientAddress)) return ApiKeyCheck.Refused(ApiKeyRefusal.AddressNotAllowed, key.Name);

        var profile = key.Profile;
        var account = profile?.User;
        if (profile == null || account == null || account.DisabledAt is not null) return ApiKeyCheck.Refused(ApiKeyRefusal.ProfileUnavailable, key.Name);

        await RecordUseAsync(key, now, clientAddress);

        var claims = ProfileAccessClaims.For(account, profile);
        claims.Add(new Claim("isAdmin", false.ToString()));
        claims.Add(new Claim(KeyIdClaim, key.Id.ToString()));
        claims.Add(new Claim(KeyNameClaim, key.Name));
        claims.AddRange(key.Scopes.Select(scope => new Claim(ScopeClaim, scope)));
        return ApiKeyCheck.Accepted(key.Id, key.Name, claims);
    }

    private async Task RecordUseAsync(ApiKey key, DateTime now, string? clientAddress)
    {
        var marker = "api-key-used:" + key.Id;
        if (cache.TryGetValue(marker, out string? lastFrom) && lastFrom == clientAddress) return;

        cache.Set(marker, clientAddress, UseRecordedEvery);
        try
        {
            await keys.MarkUsedAsync(key.Id, now, clientAddress);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't record the use of API key {Name}.", LogValue.SingleLine(key.Name));
        }
    }

    private static void Apply(ApiKey key, SaveApiKeyRequest request)
    {
        key.Scopes = Entries(request.Scopes).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList();
        key.AllowedNetworks = NormalizedNetworks(Entries(request.AllowedNetworks));
        key.ProfileId = request.ProfileId;
        key.IsEnabled = request.IsEnabled;
        key.ExpiresAt = request.ExpiresAt?.ToUniversalTime();
    }

    private static List<string> Entries(IEnumerable<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToList();

    private async Task<string?> ValidateAsync(SaveApiKeyRequest request, DateTime now, bool requireFutureExpiry)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0) return "Give the key a name.";
        if (name.Length > MaxNameLength) return $"A key's name can be at most {MaxNameLength} characters.";

        var scopes = Entries(request.Scopes);
        if (scopes.Count == 0) return "Choose at least one thing the key may do.";
        var unknown = scopes.FirstOrDefault(s => !ApiScopes.IsKnown(s));
        if (unknown != null) return $"\"{unknown}\" is not a scope this server knows.";

        var networks = Entries(request.AllowedNetworks);
        if (networks.Count > MaxNetworks) return $"A key can list at most {MaxNetworks} addresses or networks.";
        var badNetwork = networks.FirstOrDefault(n => !ApiKeyNetworks.TryNormalize(n, out _));
        if (badNetwork != null) return $"\"{badNetwork}\" is not an IP address or a network such as 192.168.1.0/24.";

        if (requireFutureExpiry && request.ExpiresAt is { } expires && expires.ToUniversalTime() <= now) return PastExpiryError;

        var profile = await users.GetProfileByIdAsync(request.ProfileId);
        if (profile == null) return "Choose the profile the key acts as.";
        var account = await users.GetUserByIdAsync(profile.UserId);
        if (account == null || account.DisabledAt is not null) return "That profile's account is turned off.";

        return null;
    }

    private static List<string> NormalizedNetworks(IEnumerable<string> entries)
    {
        var normalized = new List<string>();
        foreach (var entry in entries)
        {
            if (ApiKeyNetworks.TryNormalize(entry, out var value) && !normalized.Contains(value))
            {
                normalized.Add(value);
            }
        }
        return normalized;
    }
}

public enum ApiKeyRefusal
{
    Unknown,
    Paused,
    Expired,
    AddressNotAllowed,
    ProfileUnavailable
}

public sealed class ApiKeyCheck
{
    public bool IsAccepted { get; private init; }
    public ApiKeyRefusal? Refusal { get; private init; }
    public Guid? KeyId { get; private init; }
    public string? KeyName { get; private init; }
    public IReadOnlyList<Claim> Claims { get; private init; } = [];

    public static ApiKeyCheck Accepted(Guid keyId, string keyName, IReadOnlyList<Claim> claims) =>
        new() { IsAccepted = true, KeyId = keyId, KeyName = keyName, Claims = claims };

    public static ApiKeyCheck Refused(ApiKeyRefusal refusal, string? keyName = null) =>
        new() { Refusal = refusal, KeyName = keyName };
}

public sealed class IntegrationResult<T> where T : class
{
    public T? Value { get; private init; }
    public string? Error { get; private init; }
    public bool NotFound { get; private init; }

    public static IntegrationResult<T> Ok(T value) => new() { Value = value };

    public static IntegrationResult<T> Invalid(string error) => new() { Error = error };

    public static IntegrationResult<T> Missing() => new() { NotFound = true };
}

public class SaveApiKeyRequest
{
    public string Name { get; set; } = string.Empty;
    public List<string>? Scopes { get; set; } = new();
    public List<string>? AllowedNetworks { get; set; } = new();
    public Guid ProfileId { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTime? ExpiresAt { get; set; }
}

public class ReplaceApiKeyRequest
{
    public DateTime? ExpiresAt { get; set; }
}

public class ApiKeyVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public List<string> Scopes { get; set; } = new();
    public List<string> AllowedNetworks { get; set; } = new();
    public Guid ProfileId { get; set; }
    public string ProfileName { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public bool IsExpired { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public string? LastUsedFrom { get; set; }

    public static ApiKeyVM From(ApiKey key, DateTime now) => new()
    {
        Id = key.Id,
        Name = key.Name,
        Prefix = key.Prefix,
        Scopes = key.Scopes.ToList(),
        AllowedNetworks = key.AllowedNetworks.ToList(),
        ProfileId = key.ProfileId,
        ProfileName = key.Profile?.Name ?? string.Empty,
        AccountName = key.Profile?.User?.DisplayName ?? string.Empty,
        IsEnabled = key.IsEnabled,
        CreatedAt = key.CreatedAt,
        ExpiresAt = key.ExpiresAt,
        IsExpired = key.ExpiresAt is { } expires && expires <= now,
        LastUsedAt = key.LastUsedAt,
        LastUsedFrom = key.LastUsedFrom
    };
}

public class CreatedApiKeyVM
{
    public ApiKeyVM Key { get; set; } = new();
    public string Secret { get; set; } = string.Empty;
}
