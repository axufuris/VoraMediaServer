using Microsoft.EntityFrameworkCore;
using Vora.Application.Integrations;
using Vora.Domain.Entities.Integrations;
using Vora.Domain.Entities.Users;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ApiKeyRepository(VoraDbContext context) : IApiKeyRepository
{
    private const string ProfileAccount = nameof(ApiKey.Profile) + "." + nameof(UserProfile.User);
    private const string ProfileSchedules = nameof(ApiKey.Profile) + "." + nameof(UserProfile.AccessSchedules);

    public Task<List<ApiKey>> GetAllAsync() =>
        context.ApiKeys.AsNoTracking()
            .Include(ProfileAccount)
            .ToListAsync();

    public Task<ApiKey?> GetAsync(Guid id) =>
        context.ApiKeys.AsNoTracking()
            .Include(ProfileAccount)
            .FirstOrDefaultAsync(k => k.Id == id);

    public Task<ApiKey?> GetByHashAsync(string keyHash) =>
        context.ApiKeys.AsNoTracking()
            .AsSplitQuery()
            .Include(ProfileAccount)
            .Include(ProfileSchedules)
            .FirstOrDefaultAsync(k => k.KeyHash == keyHash);

    public async Task AddAsync(ApiKey key)
    {
        context.ApiKeys.Add(key);
        await context.SaveChangesAsync();
    }

    public async Task UpdateAsync(ApiKey key)
    {
        await context.ApiKeys
            .Where(k => k.Id == key.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(k => k.Name, key.Name)
                .SetProperty(k => k.Scopes, key.Scopes)
                .SetProperty(k => k.AllowedNetworks, key.AllowedNetworks)
                .SetProperty(k => k.ProfileId, key.ProfileId)
                .SetProperty(k => k.IsEnabled, key.IsEnabled)
                .SetProperty(k => k.ExpiresAt, key.ExpiresAt));
    }

    public async Task<bool> ReplaceSecretAsync(Guid id, string prefix, string keyHash, DateTime? expiresAt) =>
        await context.ApiKeys
            .Where(k => k.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(k => k.Prefix, prefix)
                .SetProperty(k => k.KeyHash, keyHash)
                .SetProperty(k => k.ExpiresAt, k => expiresAt ?? k.ExpiresAt)
                .SetProperty(k => k.LastUsedAt, (DateTime?)null)
                .SetProperty(k => k.LastUsedFrom, (string?)null)) > 0;

    public async Task<bool> DeleteAsync(Guid id) =>
        await context.ApiKeys.Where(k => k.Id == id).ExecuteDeleteAsync() > 0;

    public Task MarkUsedAsync(Guid id, DateTime at, string? from) =>
        context.ApiKeys
            .Where(k => k.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(k => k.LastUsedAt, at)
                .SetProperty(k => k.LastUsedFrom, from));
}
