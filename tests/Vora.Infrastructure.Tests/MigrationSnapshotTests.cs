using Microsoft.EntityFrameworkCore;
using Vora.Infrastructure.Persistence;
using Xunit;

namespace Vora.Infrastructure.Tests;

public class MigrationSnapshotTests
{
    [Fact]
    public void The_migrations_snapshot_matches_the_model()
    {
        using var db = new VoraDbContext(new DbContextOptionsBuilder<VoraDbContext>()
            .UseNpgsql("Host=localhost;Database=vora_model_only", npgsql => npgsql.UseVector())
            .Options);

        db.Database.HasPendingModelChanges().Should().BeFalse("a model change needs the same change in VoraDbContextModelSnapshot and the ChangesSinceInitial designer");
    }
}
