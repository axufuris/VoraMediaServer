using Vora.Domain.Entities.Iptv;

namespace Vora.Application.Iptv;

public interface IProgramReminderRepository
{
    Task<List<ProgramReminder>> ListEndingAfterAsync(Guid profileId, DateTime endsAfter);
    Task<ProgramReminder> AddOrGetAsync(ProgramReminder reminder);
    Task<bool> DeleteAsync(Guid profileId, Guid reminderId);
    Task<List<ProgramReminder>> ListUnsentStartingByAsync(DateTime cutoff);
    Task MarkNotifiedAsync(IReadOnlyCollection<Guid> reminderIds, DateTime notifiedAt);
    Task<int> DeleteEndedBeforeAsync(DateTime cutoff);
}
