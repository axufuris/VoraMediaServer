using Microsoft.EntityFrameworkCore;
using Vora.Application.Users.AccessTemplates;
using Vora.Domain.Entities.Users;

namespace Vora.Infrastructure.Persistence.Repositories;

public class AccessTemplateRepository(VoraDbContext context) : IAccessTemplateRepository
{
    public Task<List<AccessTemplateVM>> GetAllAsync() =>
        context.AccessTemplates
            .AsNoTracking()
            .OrderByDescending(t => t.IsDefault)
            .ThenBy(t => t.Name)
            .Select(AccessTemplateVM.ProjectionWith(context.Users))
            .ToListAsync();

    public Task<AccessTemplate?> GetByIdAsync(Guid id) =>
        context.AccessTemplates.FirstOrDefaultAsync(t => t.Id == id);

    public Task<AccessTemplate?> GetDefaultAsync() =>
        context.AccessTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.IsDefault);

    public Task<bool> ExistsAsync(Guid id) =>
        context.AccessTemplates.AnyAsync(t => t.Id == id);

    public Task<bool> NameInUseAsync(string name, Guid? exceptId)
    {
        var lowered = name.ToLower();
        return context.AccessTemplates.AnyAsync(t => t.Name.ToLower() == lowered && t.Id != exceptId);
    }

    public async Task AddAsync(AccessTemplate template)
    {
        await context.AccessTemplates.AddAsync(template);
        await context.SaveChangesAsync();
    }

    public Task ClearDefaultExceptAsync(Guid templateId) =>
        context.AccessTemplates
            .Where(t => t.IsDefault && t.Id != templateId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.IsDefault, false));

    public Task<List<User>> GetLinkedUsersAsync(Guid templateId) =>
        context.Users.Where(u => u.AccessTemplateId == templateId && !u.IsAdmin).ToListAsync();

    public Task<List<User>> GetUsersAsync(IReadOnlyCollection<Guid> userIds) =>
        context.Users.Where(u => userIds.Contains(u.Id)).ToListAsync();

    public async Task<bool> DeleteAsync(Guid id) =>
        await context.AccessTemplates.Where(t => t.Id == id).ExecuteDeleteAsync() > 0;

    public Task SaveChangesAsync() => context.SaveChangesAsync();
}
