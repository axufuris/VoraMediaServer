using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Users.AccessTemplates;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Tests.Users;

public class AccessTemplateManagerTests
{
    private readonly IAccessTemplateRepository _repo = Substitute.For<IAccessTemplateRepository>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly AccessTemplateManager _manager;

    public AccessTemplateManagerTests()
    {
        _repo.GetAllAsync().Returns(_ => new List<AccessTemplateVM>());
        _manager = new AccessTemplateManager(_repo, _notifier, NullLogger<AccessTemplateManager>.Instance);
    }

    private static SaveAccessTemplateRequest Request(string name = "Family") => new()
    {
        Name = name,
        HasAllLibraryAccess = false,
        AllowedLibraryIds = [Guid.NewGuid()],
        CanRequestMedia = true
    };

    private static User Account(bool isAdmin = false) => new()
    {
        Email = $"{Guid.NewGuid():N}@example.test",
        DisplayName = "Someone",
        IsAdmin = isAdmin
    };

    [Theory]
    [InlineData("", AccessTemplateOutcome.NameRequired)]
    [InlineData("   ", AccessTemplateOutcome.NameRequired)]
    public async Task A_template_needs_a_name(string name, AccessTemplateOutcome expected)
    {
        var result = await _manager.CreateAsync(Request(name));

        result.Outcome.Should().Be(expected);
        await _repo.DidNotReceive().AddAsync(Arg.Any<AccessTemplate>());
    }

    [Fact]
    public async Task A_name_longer_than_the_column_is_refused()
    {
        var result = await _manager.CreateAsync(Request(new string('a', AccessTemplateLimits.NameLength + 1)));

        result.Outcome.Should().Be(AccessTemplateOutcome.NameTooLong);
    }

    [Fact]
    public async Task Two_templates_cannot_share_a_name()
    {
        _repo.NameInUseAsync("Family", null).Returns(true);

        var result = await _manager.CreateAsync(Request(" Family "));

        result.Outcome.Should().Be(AccessTemplateOutcome.NameInUse);
        await _repo.DidNotReceive().AddAsync(Arg.Any<AccessTemplate>());
    }

    [Fact]
    public async Task A_new_default_template_takes_the_default_from_the_old_one()
    {
        var request = Request();
        request.IsDefault = true;

        var result = await _manager.CreateAsync(request);

        result.Outcome.Should().Be(AccessTemplateOutcome.Done);
        await _repo.Received(1).AddAsync(Arg.Is<AccessTemplate>(t => t.IsDefault && t.Name == "Family"));
        await _repo.Received(1).ClearDefaultExceptAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task All_libraries_keeps_no_list_of_libraries()
    {
        var request = Request();
        request.HasAllLibraryAccess = true;

        await _manager.CreateAsync(request);

        await _repo.Received(1).AddAsync(Arg.Is<AccessTemplate>(t => t.HasAllLibraryAccess && t.AllowedLibraryIds.Count == 0));
    }

    [Fact]
    public async Task Changing_a_template_changes_every_account_on_it_and_signs_them_in_again()
    {
        var template = new AccessTemplate { Name = "Family" };
        var sam = Account();
        var jo = Account();
        sam.AccessTemplateId = template.Id;
        jo.AccessTemplateId = template.Id;
        var samStamp = sam.SecurityStamp;
        _repo.GetByIdAsync(template.Id).Returns(template);
        _repo.GetLinkedUsersAsync(template.Id).Returns([sam, jo]);
        var request = Request();
        request.CanRecordLiveTv = true;

        var result = await _manager.UpdateAsync(template.Id, request);

        result.Outcome.Should().Be(AccessTemplateOutcome.Done);
        foreach (var account in new[] { sam, jo })
        {
            account.HasAllLibraryAccess.Should().BeFalse();
            account.AllowedLibraryIds.Should().Equal(request.AllowedLibraryIds);
            account.CanRecordLiveTv.Should().BeTrue();
            account.AccessTemplateId.Should().Be(template.Id);
            await _notifier.Received(1).NotifyUserAccessUpdatedAsync(account.Id);
        }
        sam.SecurityStamp.Should().NotBe(samStamp);
        await _repo.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task Renaming_a_template_or_making_it_the_default_leaves_its_accounts_signed_in()
    {
        var template = new AccessTemplate { Name = "Family", CanRequestMedia = true };
        _repo.GetByIdAsync(template.Id).Returns(template);
        var request = new SaveAccessTemplateRequest { Name = "Household", IsDefault = true, CanRequestMedia = true };

        var result = await _manager.UpdateAsync(template.Id, request);

        result.Outcome.Should().Be(AccessTemplateOutcome.Done);
        template.Name.Should().Be("Household");
        template.IsDefault.Should().BeTrue();
        await _repo.DidNotReceive().GetLinkedUsersAsync(Arg.Any<Guid>());
        await _repo.Received(1).ClearDefaultExceptAsync(template.Id);
        await _repo.Received(1).SaveChangesAsync();
        await _notifier.DidNotReceiveWithAnyArgs().NotifyUserAccessUpdatedAsync(default);
    }

    [Fact]
    public async Task Changing_a_template_that_is_gone_is_not_found()
    {
        var result = await _manager.UpdateAsync(Guid.NewGuid(), Request());

        result.Outcome.Should().Be(AccessTemplateOutcome.NotFound);
        await _repo.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task Applying_a_template_skips_admins_and_counts_accounts_that_are_gone()
    {
        var template = new AccessTemplate { Name = "Kids", HasAllLibraryAccess = false, AllowedLibraryIds = [Guid.NewGuid()] };
        var kid = Account();
        var admin = Account(isAdmin: true);
        _repo.GetByIdAsync(template.Id).Returns(template);
        _repo.GetUsersAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns([kid, admin]);

        var result = await _manager.ApplyAsync(template.Id, [kid.Id, admin.Id, Guid.NewGuid(), kid.Id]);

        result.Counts.Should().BeEquivalentTo(new ApplyAccessTemplateResponse { Applied = 1, SkippedAdmins = 1, NotFound = 1 });
        kid.AccessTemplateId.Should().Be(template.Id);
        kid.AllowedLibraryIds.Should().Equal(template.AllowedLibraryIds);
        kid.AllowedLibraryIds.Should().NotBeSameAs(template.AllowedLibraryIds);
        admin.AccessTemplateId.Should().BeNull();
        admin.HasAllLibraryAccess.Should().BeTrue();
        await _notifier.Received(1).NotifyUserAccessUpdatedAsync(kid.Id);
        await _notifier.DidNotReceive().NotifyUserAccessUpdatedAsync(admin.Id);
    }

    [Fact]
    public async Task Applying_a_template_that_is_gone_changes_nothing()
    {
        var result = await _manager.ApplyAsync(Guid.NewGuid(), [Guid.NewGuid()]);

        result.Outcome.Should().Be(AccessTemplateOutcome.NotFound);
        await _repo.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task A_new_account_takes_the_chosen_template_else_the_default_else_none()
    {
        var chosen = new AccessTemplate { Name = "Kids" };
        var fallback = new AccessTemplate { Name = "Family", IsDefault = true };
        _repo.GetByIdAsync(chosen.Id).Returns(chosen);

        (await _manager.ForNewAccountAsync(null)).Should().BeNull();

        _repo.GetDefaultAsync().Returns(fallback);

        (await _manager.ForNewAccountAsync(chosen.Id)).Should().BeSameAs(chosen);
        (await _manager.ForNewAccountAsync(Guid.NewGuid())).Should().BeSameAs(fallback);
        (await _manager.ForNewAccountAsync(null)).Should().BeSameAs(fallback);
    }
}
