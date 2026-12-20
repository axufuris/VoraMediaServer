using Vora.Application.Analysis;
using Vora.Application.Iptv.Dtos;
using Vora.Application.Iptv.ViewModels;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;

namespace Vora.Application.Iptv;

public enum AddReminderOutcome
{
    Added,
    NotFound,
    AlreadyStarted
}

public sealed record AddReminderResult(AddReminderOutcome Outcome, ProgramReminderVM? Reminder);

public interface IProgramReminderManager
{
    Task<List<ProgramReminderVM>> ListAsync(Guid profileId);
    Task<AddReminderResult> AddAsync(Guid userId, Guid profileId, Guid channelId, string programId);
    Task<bool> RemoveAsync(Guid profileId, Guid reminderId);
    Task<int> SendDueAsync();
}

public class ProgramReminderManager(
    IProgramReminderRepository reminders,
    IIptvRepository iptv,
    IIptvEpgService epg,
    IClientNotifier notifier,
    TimeProvider clock) : IProgramReminderManager
{
    public static readonly TimeSpan Lead = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan KeptAfterEnd = TimeSpan.FromDays(1);
    private const int GuideDays = 14;

    public async Task<List<ProgramReminderVM>> ListAsync(Guid profileId)
    {
        var rows = await reminders.ListEndingAfterAsync(profileId, Now);
        return rows.Select(ToView).OfType<ProgramReminderVM>().ToList();
    }

    public async Task<AddReminderResult> AddAsync(Guid userId, Guid profileId, Guid channelId, string programId)
    {
        var channel = await iptv.GetChannelByIdAsync(channelId);
        if (channel is null || channel.Kind != IptvChannelKind.Tv) return new AddReminderResult(AddReminderOutcome.NotFound, null);

        var now = Now;
        var guide = await epg.GetFilteredGuideAsync(userId, profileId, [channel.ExternalChannelId], now, now.AddDays(GuideDays));
        var program = ProgramIn(guide, channel.ExternalChannelId, programId);
        if (program is null) return new AddReminderResult(AddReminderOutcome.NotFound, null);
        if (program.StartTime <= now) return new AddReminderResult(AddReminderOutcome.AlreadyStarted, null);

        var saved = await reminders.AddOrGetAsync(new ProgramReminder
        {
            ProfileId = profileId,
            ChannelId = channel.Id,
            ProgramId = program.Id,
            Title = program.Title,
            StartTime = program.StartTime,
            EndTime = program.EndTime,
            CreatedAt = now
        });
        await notifier.NotifyProgramRemindersUpdatedAsync(profileId);
        return new AddReminderResult(AddReminderOutcome.Added, ToView(saved));
    }

    public async Task<bool> RemoveAsync(Guid profileId, Guid reminderId)
    {
        if (!await reminders.DeleteAsync(profileId, reminderId)) return false;
        await notifier.NotifyProgramRemindersUpdatedAsync(profileId);
        return true;
    }

    public async Task<int> SendDueAsync()
    {
        var now = Now;
        var due = await reminders.ListUnsentStartingByAsync(now + Lead);
        var sent = 0;
        foreach (var reminder in due)
        {
            if (reminder.EndTime <= now || reminder.Channel is not { IsHiddenByAdmin: false }) continue;
            if (ToView(reminder) is not { } view) continue;
            await notifier.NotifyProgramReminderDueAsync(reminder.ProfileId, view);
            sent++;
        }

        if (due.Count > 0) await reminders.MarkNotifiedAsync(due.Select(r => r.Id).ToList(), now);
        await reminders.DeleteEndedBeforeAsync(now - KeptAfterEnd);
        return sent;
    }

    internal static IptvProgramDto? ProgramIn(Dictionary<string, List<IptvProgramDto>> guide, string externalChannelId, string programId) =>
        guide
            .Where(entry => string.Equals(entry.Key, externalChannelId, StringComparison.OrdinalIgnoreCase))
            .SelectMany(entry => entry.Value)
            .FirstOrDefault(p => p.Id == programId);

    private ProgramReminderVM? ToView(ProgramReminder reminder) =>
        reminder.Channel is not { } channel
            ? null
            : new ProgramReminderVM
            {
                Id = reminder.Id,
                Channel = IptvPlaylistView.ClientChannel(channel, channel.Playlist, epg.GuideLogoFor),
                ProgramId = reminder.ProgramId,
                Title = reminder.Title,
                StartTime = reminder.StartTime,
                EndTime = reminder.EndTime,
                NotifiedAt = reminder.NotifiedAt
            };

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
}
