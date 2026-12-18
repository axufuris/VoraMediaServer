using Vora.Domain.Entities.Users;

namespace Vora.Application.Users.AccessTemplates;

public interface IAccessTemplateRepository
{
    Task<List<AccessTemplateVM>> GetAllAsync();
    Task<AccessTemplate?> GetByIdAsync(Guid id);
    Task<AccessTemplate?> GetDefaultAsync();
    Task<bool> ExistsAsync(Guid id);
    Task<bool> NameInUseAsync(string name, Guid? exceptId);
    Task AddAsync(AccessTemplate template);
    Task ClearDefaultExceptAsync(Guid templateId);
    Task<List<User>> GetLinkedUsersAsync(Guid templateId);
    Task<List<User>> GetUsersAsync(IReadOnlyCollection<Guid> userIds);
    Task<bool> DeleteAsync(Guid id);
    Task SaveChangesAsync();
}
