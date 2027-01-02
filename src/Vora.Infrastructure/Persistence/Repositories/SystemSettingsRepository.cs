using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vora.Application.Settings;
using Vora.Application.Settings.Dtos;
using Vora.Application.Settings.ViewModels;
using Vora.Domain.Entities.Settings;

namespace Vora.Infrastructure.Persistence.Repositories;

public class SystemSettingsRepository(VoraDbContext dbContext) : ISystemSettingsRepository
{
    private const int DefaultPublicPort = 32080;

    public async Task<ServerSetting> GetSettingsAsync()
    {
        var settings = await dbContext.ServerSettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync();
        return settings ?? await GetSettingsForUpdateAsync();
    }

    public async Task<ServerSetting> GetSettingsForUpdateAsync()
    {
        var settings = await dbContext.ServerSettings.OrderBy(s => s.Id).FirstOrDefaultAsync();
        if (settings != null)
        {
            return settings;
        }

        settings = new ServerSetting();
        await dbContext.ServerSettings.AddAsync(settings);
        await dbContext.SaveChangesAsync();
        return settings;
    }

    public Task SaveChangesAsync() => dbContext.SaveChangesAsync();

    public async Task<ServerSettingsVM> GetServerSettingsVMAsync()
    {
        var vm = await dbContext.ServerSettings
            .AsNoTracking()
            .OrderBy(s => s.Id)
            .Select(ServerSettingsVM.Projection)
            .FirstOrDefaultAsync();

        if (vm != null)
        {
            return vm;
        }

        await GetSettingsForUpdateAsync();

        return await dbContext.ServerSettings
            .AsNoTracking()
            .OrderBy(s => s.Id)
            .Select(ServerSettingsVM.Projection)
            .FirstAsync();
    }

    public async Task<RemoteAccessSettingsDto> GetRemoteAccessSettingsAsync()
    {
        var dto = await dbContext.ServerSettings
            .AsNoTracking()
            .OrderBy(s => s.Id)
            .Select(RemoteAccessSettingsDto.Projection)
            .FirstOrDefaultAsync();

        return dto ?? new RemoteAccessSettingsDto
        {
            EnableRemoteAccess = true,
            ManuallySpecifyPublicPort = false,
            PublicPort = DefaultPublicPort
        };
    }

    public async Task<string?> GetPluginSettingAsync(string pluginId, string key)
    {
        var setting = await dbContext.PluginSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.PluginId == pluginId && s.Key == key);
        return setting?.Value;
    }

    public Task<Dictionary<string, string>> GetAllPluginSettingsAsync(string pluginId) =>
        dbContext.PluginSettings
            .AsNoTracking()
            .Where(s => s.PluginId == pluginId)
            .ToDictionaryAsync(s => s.Key, s => s.Value);

    public async Task SetPluginSettingAsync(string pluginId, string key, string value)
    {
        var setting = await PluginSettingForUpdateAsync(pluginId, key);
        if (setting != null)
        {
            setting.Value = value;
            await dbContext.SaveChangesAsync();
            return;
        }

        var added = new PluginSettingValue { PluginId = pluginId, Key = key, Value = value };
        dbContext.PluginSettings.Add(added);
        try
        {
            await dbContext.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, TableName: "PluginSettings" })
        {
            // Two tasks can save a setting for the first time at the same moment.
            dbContext.Entry(added).State = EntityState.Detached;
            if (await PluginSettingForUpdateAsync(pluginId, key) is not { } saved) throw;
            saved.Value = value;
            await dbContext.SaveChangesAsync();
        }
    }

    private Task<PluginSettingValue?> PluginSettingForUpdateAsync(string pluginId, string key) =>
        dbContext.PluginSettings.FirstOrDefaultAsync(s => s.PluginId == pluginId && s.Key == key);
}
