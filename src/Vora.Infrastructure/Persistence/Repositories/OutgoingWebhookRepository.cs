using Microsoft.EntityFrameworkCore;
using Vora.Application.Integrations;
using Vora.Domain.Entities.Integrations;

namespace Vora.Infrastructure.Persistence.Repositories;

public class OutgoingWebhookRepository(VoraDbContext context) : IOutgoingWebhookRepository
{
    public Task<List<OutgoingWebhook>> GetAllAsync() =>
        context.OutgoingWebhooks.AsNoTracking().ToListAsync();

    public Task<OutgoingWebhook?> GetAsync(Guid id) =>
        context.OutgoingWebhooks.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id);

    public async Task AddAsync(OutgoingWebhook webhook)
    {
        context.OutgoingWebhooks.Add(webhook);
        await context.SaveChangesAsync();
    }

    public async Task UpdateAsync(OutgoingWebhook webhook)
    {
        context.OutgoingWebhooks.Update(webhook);
        await context.SaveChangesAsync();
    }

    public async Task<bool> DeleteAsync(Guid id) =>
        await context.OutgoingWebhooks.Where(w => w.Id == id).ExecuteDeleteAsync() > 0;
}
