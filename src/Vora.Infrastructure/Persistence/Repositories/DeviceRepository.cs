using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Devices;
using Vora.Domain.Entities.Users;

namespace Vora.Infrastructure.Persistence.Repositories;

public class DeviceRepository(VoraDbContext context) : IDeviceRepository
{
    public Task<List<T>> GetProjectedDevicesAsync<T>(Expression<Func<ClientDevice, T>> projection) =>
        context.ClientDevices
            .AsNoTracking()
            .OrderByDescending(d => d.LastConnectedAt)
            .Select(projection)
            .ToListAsync();

    public Task<ClientDevice?> GetDeviceByIdAsync(Guid id) =>
        context.ClientDevices.FindAsync(id).AsTask();

    public Task<bool> IsDeviceIdBlockedAsync(string deviceId) =>
        context.ClientDevices.AsNoTracking().AnyAsync(d => d.DeviceId == deviceId && d.IsBlocked);

    public async Task UpdateDeviceAsync(ClientDevice device)
    {
        context.ClientDevices.Update(device);
        await context.SaveChangesAsync();
    }

    public async Task DeleteDeviceAsync(ClientDevice device)
    {
        context.ClientDevices.Remove(device);
        await context.SaveChangesAsync();
    }

    public async Task<int> UseReadableNamesAsync()
    {
        var renamed = new Dictionary<string, string>();
        var changed = 0;
        foreach (var device in await context.ClientDevices.ToListAsync())
        {
            if (DeviceDisplayName.For(device.DeviceName, device.DeviceType) is not { } readable || readable == device.DeviceName) continue;
            renamed[device.DeviceName] = readable;
            device.DeviceName = readable;
            changed++;
        }
        if (changed > 0) await context.SaveChangesAsync();

        var readingNames = await context.UserReadingStates.Select(s => s.DeviceName)
            .Union(context.ReadingHistory.Select(h => h.DeviceName))
            .Where(name => name != null)
            .ToListAsync();
        foreach (var old in readingNames.OfType<string>())
        {
            var readable = renamed.GetValueOrDefault(old) ?? DeviceDisplayName.For(old);
            if (readable == null || readable == old) continue;
            await context.UserReadingStates.Where(s => s.DeviceName == old).ExecuteUpdateAsync(s => s.SetProperty(x => x.DeviceName, readable));
            await context.ReadingHistory.Where(h => h.DeviceName == old).ExecuteUpdateAsync(s => s.SetProperty(x => x.DeviceName, readable));
        }
        return changed;
    }

    public async Task UpsertDeviceCapabilitiesAsync(ClientDevice device)
    {
        var existing = await context.ClientDevices.FirstOrDefaultAsync(d => d.DeviceId == device.DeviceId);

        if (existing == null)
        {
            try
            {
                context.ClientDevices.Add(device);
                await context.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException)
            {
                context.ChangeTracker.Clear();
                existing = await context.ClientDevices.FirstOrDefaultAsync(d => d.DeviceId == device.DeviceId);
                if (existing == null)
                {
                    throw;
                }
            }
        }

        ApplyCapabilities(existing, device);
        context.ClientDevices.Update(existing);
        await context.SaveChangesAsync();
    }

    private static void ApplyCapabilities(ClientDevice target, ClientDevice source)
    {
        target.SupportedVideoCodecs = source.SupportedVideoCodecs;
        target.SupportedAudioCodecs = source.SupportedAudioCodecs;
        target.SupportedContainers = source.SupportedContainers;
        target.MaxAudioChannels = source.MaxAudioChannels;
        target.SupportedHdrFormats = source.SupportedHdrFormats;
        target.DolbyVisionProfiles = source.DolbyVisionProfiles;
        target.MaxVideoBitDepth = source.MaxVideoBitDepth;
        target.RendersImageSubtitles = source.RendersImageSubtitles;
        target.LastConnectedAt = source.LastConnectedAt;
    }
}
