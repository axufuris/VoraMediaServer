using Microsoft.EntityFrameworkCore;
using Vora.Application.Maintenance;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class DatabaseSizeReader : IDatabaseSizeReader
{
    private readonly VoraDbContext _context;

    public DatabaseSizeReader(VoraDbContext context)
    {
        _context = context;
    }

    public async Task<long> GetSizeBytesAsync(CancellationToken cancellationToken = default)
    {
        var sizes = await _context.Database
            .SqlQuery<long>($"SELECT pg_database_size(current_database()) AS \"Value\"")
            .ToListAsync(cancellationToken);
        return sizes.Single();
    }
}
