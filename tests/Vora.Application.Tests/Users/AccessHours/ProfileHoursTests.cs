using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Auth;
using Vora.Application.Settings;
using Vora.Application.Settings.Schedules;
using Vora.Application.Streaming;
using Vora.Application.Users;
using Vora.Application.Users.AccessHours;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Tests.Users.AccessHours;

public sealed class ProfileHoursTests : IDisposable
{
    private static readonly Guid Kids = Guid.NewGuid();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new() { Now = new DateTimeOffset(2027, 1, 4, 18, 0, 0, TimeSpan.Zero) };
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IViewerTimeZone _viewer = Substitute.For<IViewerTimeZone>();
    private readonly ServiceProvider _services;
    private readonly ProfileHours _hours;

    public ProfileHoursTests()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { ScheduleTimeZone = "America/Chicago" });
        _services = new ServiceCollection().AddScoped(_ => _users).AddScoped(_ => _settings).BuildServiceProvider();
        _hours = new ProfileHours(_services.GetRequiredService<IServiceScopeFactory>(), _clock, NullLogger<ProfileHours>.Instance, _viewer);
        Save(Monday("08:00", "20:00"));
    }

    public void Dispose()
    {
        _hours.Dispose();
        _services.Dispose();
    }

    private static ProfileHoursWindow Monday(string start, string end, string zone = "") =>
        new(Kids, "Kids", DayOfWeek.Monday, TimeOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture).ToTimeSpan(), TimeOnly.Parse(end, System.Globalization.CultureInfo.InvariantCulture).ToTimeSpan(), zone);

    private void Save(params ProfileHoursWindow[] windows) => _users.GetProfileHoursAsync().Returns(windows.ToList());

    [Fact]
    public async Task Hours_are_read_in_the_servers_time_zone()
    {
        await _hours.RefreshAsync();

        // 18:00 UTC is noon in Chicago.
        _hours.StatusOf(Kids).Should().BeEquivalentTo(new { IsOpen = true, ClosesAt = new DateTime(2027, 1, 5, 2, 0, 0, DateTimeKind.Utc) });

        _clock.Now = new DateTimeOffset(2027, 1, 5, 2, 0, 0, TimeSpan.Zero);
        var closed = _hours.StatusOf(Kids);
        closed.Should().BeEquivalentTo(new { IsOpen = false, OpensAt = new DateTime(2027, 1, 11, 14, 0, 0, DateTimeKind.Utc), Message = "Kids can use Vora again next Monday at 8:00 AM." });
        _hours.Closed().Should().ContainSingle();
    }

    [Fact]
    public async Task The_message_is_in_the_readers_time_zone_also_when_the_player_is_stopped()
    {
        Save(Monday("08:00", "11:00", "America/New_York"));
        await _hours.RefreshAsync();
        _hours.Closed().Single().Message.Should().Be("Kids can use Vora again next Monday at 8:00 AM.");

        _viewer.Zone.Returns(TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles"));
        _hours.StatusOf(Kids).Should().BeEquivalentTo(new { OpensAt = new DateTime(2027, 1, 11, 13, 0, 0, DateTimeKind.Utc), Message = "Kids can use Vora again next Monday at 5:00 AM." });

        _viewer.Zone.Returns((TimeZoneInfo?)null);
        _hours.Closed().Single().Message.Should().Be("Kids can use Vora again next Monday at 5:00 AM.");
    }

    [Fact]
    public async Task A_profile_without_hours_has_no_status()
    {
        await _hours.RefreshAsync();

        _hours.StatusOf(Guid.NewGuid()).Should().BeNull();
        _hours.ClosedLongerThan(Guid.NewGuid(), TimeSpan.Zero).Should().BeFalse();
    }

    [Fact]
    public async Task A_change_counts_at_once_when_asked_and_else_within_half_a_minute()
    {
        await _hours.RefreshAsync();
        Save(Monday("08:00", "11:00"));

        await _hours.RefreshAsync();
        _hours.StatusOf(Kids)?.IsOpen.Should().BeTrue();

        _clock.Now += TimeSpan.FromSeconds(31);
        await _hours.RefreshAsync();
        _hours.StatusOf(Kids)?.IsOpen.Should().BeFalse();

        Save();
        await _hours.RefreshAsync(now: true);
        _hours.StatusOf(Kids).Should().BeNull();
    }

    [Fact]
    public async Task The_last_known_hours_stay_when_they_cannot_be_read()
    {
        Save(Monday("08:00", "11:00"));
        await _hours.RefreshAsync();
        _users.GetProfileHoursAsync().Returns<List<ProfileHoursWindow>>(_ => throw new InvalidOperationException("The database is away."));

        await _hours.RefreshAsync(now: true);

        _hours.StatusOf(Kids)?.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task The_grace_is_counted_from_the_closing_time()
    {
        await _hours.RefreshAsync();

        _clock.Now = new DateTimeOffset(2027, 1, 5, 2, 0, 30, TimeSpan.Zero);
        _hours.ClosedLongerThan(Kids, TimeSpan.FromMinutes(1)).Should().BeFalse();

        _clock.Now = new DateTimeOffset(2027, 1, 5, 2, 1, 30, TimeSpan.Zero);
        _hours.ClosedLongerThan(Kids, TimeSpan.FromMinutes(1)).Should().BeTrue();
    }

    [Fact]
    public async Task A_closed_profiles_streams_are_stopped_with_the_reason()
    {
        Save(Monday("08:00", "11:00"));
        await _hours.RefreshAsync();
        var playing = Guid.NewGuid();
        var streams = Substitute.For<IStreamRepository>();
        streams.GetActiveSessionsOfProfilesAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == Kids)).Returns([(playing, Kids)]);
        var commands = Substitute.For<IStreamCommandManager>();

        (await new ClosedProfileStreams(_hours, streams, commands, NullLogger<ClosedProfileStreams>.Instance).StopAsync()).Should().Be(1);

        await commands.Received(1).SendAsync(playing, "stop", "Outside this profile's allowed hours. Kids can use Vora again next Monday at 8:00 AM.");
    }

    [Fact]
    public async Task Nothing_is_asked_while_every_profile_is_open()
    {
        await _hours.RefreshAsync();
        var streams = Substitute.For<IStreamRepository>();

        await new ClosedProfileStreams(_hours, streams, Substitute.For<IStreamCommandManager>(), NullLogger<ClosedProfileStreams>.Instance).StopAsync();

        streams.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public void A_signed_link_is_refused_once_its_profile_is_not_admitted()
    {
        var viewer = Substitute.For<ILinkViewer>();
        viewer.ProfileId.Returns(Kids);
        viewer.Admits(Kids).Returns(true);
        var options = Options.Create(new JwtOptions { SecretKey = new string('k', 64) });
        var signer = new StreamingTokenSigner(options, NullLogger<StreamingTokenSigner>.Instance, viewer);
        var link = signer.Sign("book", "1|2", TimeSpan.FromHours(1));

        signer.TryVerify(link, "book", out var payload).Should().BeTrue();
        payload.Should().Be("1|2");
        signer.TryVerify(link, "dvr", out _).Should().BeFalse();

        viewer.Admits(Kids).Returns(false);
        signer.TryVerify(link, "book", out payload).Should().BeFalse();
        payload.Should().BeEmpty();
    }

    [Fact]
    public void A_link_signed_before_links_named_a_profile_still_opens()
    {
        var options = Options.Create(new JwtOptions { SecretKey = new string('k', 64) });
        var link = new StreamingTokenSigner(options, NullLogger<StreamingTokenSigner>.Instance).Sign("book", "1", TimeSpan.FromHours(1));

        new StreamingTokenSigner(options, NullLogger<StreamingTokenSigner>.Instance, Substitute.For<ILinkViewer>()).TryVerify(link, "book", out var payload).Should().BeTrue();
        payload.Should().Be("1");
    }

    [Theory]
    [InlineData(1, "08:00", "20:00", true)]
    [InlineData(1, "8:00", "24:00", true)]
    [InlineData(1, "08:00:00", "20:00:00", true)]
    [InlineData(7, "08:00", "20:00", false)]
    [InlineData(1, "8", "20:00", false)]
    [InlineData(1, "08:00", "25:00", false)]
    [InlineData(1, "", "20:00", false)]
    public void A_time_block_that_cannot_be_read_is_named(int day, string start, string end, bool fine) =>
        (ScheduleTimes.ProblemWith([new ProfileScheduleVM { DayOfWeek = day, StartTime = start, EndTime = end }]) == null).Should().Be(fine);
}
