using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Auth;
using Vora.Application.Email;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Users.AccessTemplates;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Tests.Auth;

public class InvitationExpiryTests
{
    private readonly IInvitationRepository _invitations = Substitute.For<IInvitationRepository>();

    private InvitationManager Manager() => new(
        _invitations,
        Substitute.For<IUserRepository>(),
        Substitute.For<ISystemSettingsRepository>(),
        Substitute.For<IAccessTemplateRepository>(),
        Substitute.For<IEmailService>(),
        NullLogger<InvitationManager>.Instance);

    private void Stored(Guid id) => _invitations.SetExpiryAsync(id, Arg.Any<DateTime>())
        .Returns(call => new InvitationTicket { Id = id, Email = "friend@example.com", TokenHash = "hash", ExpiresAt = call.ArgAt<DateTime>(1) });

    [Theory]
    [InlineData(30, 30)]
    [InlineData(60, 60)]
    [InlineData(500, 60)]
    [InlineData(0, 1)]
    [InlineData(-4, 1)]
    public async Task The_new_expiry_is_that_many_days_from_now_within_the_limits(int asked, int given)
    {
        var id = Guid.NewGuid();
        Stored(id);
        var before = DateTime.UtcNow;

        var invitation = await Manager().SetExpiryAsync(id, asked);

        invitation.Should().NotBeNull();
        invitation?.ExpiresAt.Should().BeOnOrAfter(before.AddDays(given)).And.BeOnOrBefore(DateTime.UtcNow.AddDays(given));
    }

    [Fact]
    public async Task An_unknown_invitation_is_not_found()
    {
        _invitations.SetExpiryAsync(Arg.Any<Guid>(), Arg.Any<DateTime>()).Returns((InvitationTicket?)null);

        var invitation = await Manager().SetExpiryAsync(Guid.NewGuid(), 7);

        invitation.Should().BeNull();
    }
}
