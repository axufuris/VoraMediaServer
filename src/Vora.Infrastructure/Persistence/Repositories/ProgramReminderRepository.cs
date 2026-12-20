using Microsoft.EntityFrameworkCore;
using Vora.Application.Iptv;
using Vora.Domain.Entities.Iptv;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ProgramReminderRepository(VoraDbContext context) : IProgramReminderRepository
{
    public Task<List<ProgramReminder>> ListEndingAfterAsync(Guid profileId, DateTime endsAfter) =>
        WithChannel()
            .Where(r => r.ProfileId == profileId && r.EndTime > endsAfter)
            .OrderBy(r => r.StartTime)
            .ThenBy(r => r.Id)
            .ToListAsync();

    public async Task<ProgramReminder> AddOrGetAsync(ProgramReminder reminder)
    {
        if (await FindAsync(reminder.ProfileId, reminder.ChannelId, reminder.StartTime) is { } existing) return existing;

        try
        {
            context.ProgramReminders.Add(reminder);
            await context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            context.ChangeTracker.Clear();
        }

        return await FindAsync(reminder.ProfileId, reminder.ChannelId, reminder.StartTime)
            ?? throw new InvalidOperationException("The reminder was not saved.");
    }

    public async Task<bool> DeleteAsync(Guid profileId, Guid reminderId) =>
        await context.ProgramReminders
            .Where(r => r.Id == reminderId && r.ProfileId == profileId)
            .ExecuteDeleteAsync() > 0;

    public Task<List<ProgramReminder>> ListUnsentStartingByAsync(DateTime cutoff) =>
        WithChannel()
            .Where(r => r.NotifiedAt == null && r.StartTime <= cutoff)
            .OrderBy(r => r.StartTime)
            .ThenBy(r => r.Id)
            .ToListAsync();

    public async Task MarkNotifiedAsync(IReadOnlyCollection<Guid> reminderIds, DateTime notifiedAt)
    {
        var ids = reminderIds.ToList();
        await context.ProgramReminders
            .Where(r => ids.Contains(r.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.NotifiedAt, notifiedAt));
    }

    public Task<int> DeleteEndedBeforeAsync(DateTime cutoff) =>
        context.ProgramReminders
            .Where(r => r.EndTime < cutoff)
            .ExecuteDeleteAsync();

    private Task<ProgramReminder?> FindAsync(Guid profileId, Guid channelId, DateTime startTime) =>
        WithChannel()
            .Where(r => r.ProfileId == profileId && r.ChannelId == channelId && r.StartTime == startTime)
            .OrderBy(r => r.Id)
            .FirstOrDefaultAsync();

    private IQueryable<ProgramReminder> WithChannel() =>
        context.ProgramReminders
            .AsNoTracking()
            .Include($"{nameof(ProgramReminder.Channel)}.{nameof(IptvChannel.Playlist)}");
}
