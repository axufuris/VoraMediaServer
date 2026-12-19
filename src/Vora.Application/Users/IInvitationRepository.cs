using Vora.Domain.Entities.Users;

namespace Vora.Application.Users;

public interface IInvitationRepository
{
    Task CreateAsync(InvitationTicket ticket);
    Task<InvitationTicket?> GetByTokenHashAsync(string tokenHash);
    Task<IReadOnlyList<InvitationTicket>> GetAllActiveAsync();
    Task<bool> DeleteAsync(Guid id);
    Task<InvitationTicket?> SetExpiryAsync(Guid id, DateTime expiresAt);
    Task DeleteByTokenHashAsync(string tokenHash);
    Task InvalidateOutstandingForEmailAsync(string email);
}
