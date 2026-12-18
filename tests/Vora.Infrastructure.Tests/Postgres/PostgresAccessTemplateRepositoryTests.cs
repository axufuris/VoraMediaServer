using Microsoft.EntityFrameworkCore;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresAccessTemplateRepositoryTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static User Account(string name, Guid? templateId, bool isAdmin = false) => new()
    {
        Email = $"{name}-{Guid.NewGuid():N}@example.com",
        DisplayName = name,
        IsAdmin = isAdmin,
        AccessTemplateId = templateId
    };

    private static AccessTemplate Template(string name, bool isDefault = false) =>
        new() { Name = $"{name} {Guid.NewGuid():N}", IsDefault = isDefault };

    private static async Task ClearDefaultsAsync(VoraDbContext db, CancellationToken cancellationToken) =>
        await db.AccessTemplates.Where(t => t.IsDefault).ExecuteUpdateAsync(s => s.SetProperty(t => t.IsDefault, false), cancellationToken);

    [Fact]
    public async Task Lists_the_default_first_with_the_members_on_each_template_counted()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var family = Template("Family", isDefault: true);
        var kids = Template("Kids");
        await using (var seed = database.NewContext())
        {
            await ClearDefaultsAsync(seed, cancellationToken);
            seed.AddRange(family, kids);
            await seed.SaveChangesAsync(cancellationToken);
            seed.AddRange(Account("Sam", family.Id), Account("Jo", family.Id), Account("Alex", family.Id, isAdmin: true), Account("Pat", null));
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var listed = await new AccessTemplateRepository(db).GetAllAsync();

        listed[0].Id.Should().Be(family.Id);
        listed.Single(t => t.Id == family.Id).AccountCount.Should().Be(2);
        listed.Single(t => t.Id == kids.Id).AccountCount.Should().Be(0);
    }

    [Fact]
    public async Task A_name_is_in_use_whatever_its_case_except_by_the_template_itself()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var guests = Template("Guests");
        await using (var seed = database.NewContext())
        {
            seed.Add(guests);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var repository = new AccessTemplateRepository(db);

        (await repository.NameInUseAsync(guests.Name.ToUpperInvariant(), null)).Should().BeTrue();
        (await repository.NameInUseAsync(guests.Name.ToUpperInvariant(), guests.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Making_a_template_the_default_leaves_it_the_only_default()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var family = Template("Family", isDefault: true);
        var kids = Template("Kids");
        await using (var seed = database.NewContext())
        {
            await ClearDefaultsAsync(seed, cancellationToken);
            seed.AddRange(family, kids);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using (var db = database.NewContext())
        {
            var repository = new AccessTemplateRepository(db);
            await repository.ClearDefaultExceptAsync(kids.Id);
            var tracked = await repository.GetByIdAsync(kids.Id);
            tracked.Should().NotBeNull();
            if (tracked is not null) tracked.IsDefault = true;
            await repository.SaveChangesAsync();
        }

        await using var after = database.NewContext();
        (await after.AccessTemplates.Where(t => t.IsDefault).Select(t => t.Id).ToListAsync(cancellationToken)).Should().Equal(kids.Id);
    }

    [Fact]
    public async Task Deleting_a_template_keeps_its_accounts_and_their_access_with_no_template()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var kids = Template("Kids");
        var sam = Account("Sam", null);
        sam.HasAllLibraryAccess = false;
        sam.AllowedLibraryIds = [Guid.NewGuid()];
        await using (var seed = database.NewContext())
        {
            seed.Add(kids);
            await seed.SaveChangesAsync(cancellationToken);
            sam.AccessTemplateId = kids.Id;
            seed.Add(sam);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using (var db = database.NewContext())
        {
            await new AccessTemplateRepository(db).DeleteAsync(kids.Id);
        }

        await using var after = database.NewContext();
        var stored = await after.Users.AsNoTracking().SingleAsync(u => u.Id == sam.Id, cancellationToken);
        stored.AccessTemplateId.Should().BeNull();
        stored.HasAllLibraryAccess.Should().BeFalse();
        stored.AllowedLibraryIds.Should().Equal(sam.AllowedLibraryIds);
        (await after.AccessTemplates.AnyAsync(t => t.Id == kids.Id, cancellationToken)).Should().BeFalse();
    }
}
