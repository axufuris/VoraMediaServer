using Vora.Application.Analysis;
using Vora.Application.Iptv;
using Vora.Application.Iptv.Dtos;
using Vora.Application.Iptv.ViewModels;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Iptv;

public class ProgramReminderManagerTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 15, 0, 0, DateTimeKind.Utc);

    private readonly IProgramReminderRepository _reminders = Substitute.For<IProgramReminderRepository>();
    private readonly IIptvRepository _iptv = Substitute.For<IIptvRepository>();
    private readonly IIptvEpgService _epg = Substitute.For<IIptvEpgService>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly IptvPlaylist _playlist = new() { Name = "Antenna" };
    private readonly IptvChannel _channel;
    private readonly Dictionary<string, List<IptvProgramDto>> _guide = new(StringComparer.OrdinalIgnoreCase);
    private readonly ProgramReminderManager _manager;

    public ProgramReminderManagerTests()
    {
        _channel = new IptvChannel { ExternalChannelId = "FOX.us", Name = "FOX", ChannelNumber = "2.1", StreamUrl = "http://example.com/fox", Kind = IptvChannelKind.Tv, PlaylistId = _playlist.Id, Playlist = _playlist };
        _iptv.GetChannelByIdAsync(_channel.Id).Returns(_channel);
        _epg.GetFilteredGuideAsync(_accountId, _profileId, Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>()).Returns(_ => _guide);
        _reminders.AddOrGetAsync(Arg.Any<ProgramReminder>()).Returns(call =>
        {
            var saved = call.Arg<ProgramReminder>();
            saved.Channel = _channel;
            return saved;
        });
        _manager = new ProgramReminderManager(_reminders, _iptv, _epg, _notifier, new FixedClock(Now));
    }

    private IptvProgramDto Program(string title, DateTime start)
    {
        var program = new IptvProgramDto { Id = $"fox-{start.Ticks}", ChannelId = "fox.us", Title = title, StartTime = start, EndTime = start.AddMinutes(30) };
        if (!_guide.TryGetValue("fox.us", out var list)) _guide["fox.us"] = list = [];
        list.Add(program);
        return program;
    }

    private ProgramReminder Reminder(string title, DateTime start, DateTime? notifiedAt = null) => new()
    {
        ProfileId = _profileId,
        ChannelId = _channel.Id,
        Channel = _channel,
        ProgramId = $"fox-{start.Ticks}",
        Title = title,
        StartTime = start,
        EndTime = start.AddMinutes(30),
        NotifiedAt = notifiedAt
    };

    [Fact]
    public async Task A_reminder_takes_the_programme_title_and_times_from_the_guide_not_the_request()
    {
        var program = Program("The Simpsons", Now.AddHours(4));

        var result = await _manager.AddAsync(_accountId, _profileId, _channel.Id, program.Id);

        result.Outcome.Should().Be(AddReminderOutcome.Added);
        result.Reminder?.Title.Should().Be("The Simpsons");
        result.Reminder?.StartTime.Should().Be(program.StartTime);
        result.Reminder?.Channel.Name.Should().Be("FOX");
        result.Reminder?.Channel.StreamUrl.Should().Be("vora-channel:" + _channel.Id);
        await _reminders.Received(1).AddOrGetAsync(Arg.Is<ProgramReminder>(r => r.ProfileId == _profileId && r.ChannelId == _channel.Id && r.EndTime == program.EndTime));
        await _notifier.Received(1).NotifyProgramRemindersUpdatedAsync(_profileId);
    }

    [Fact]
    public async Task A_programme_the_profile_cannot_see_in_the_guide_is_not_found()
    {
        Program("The Simpsons", Now.AddHours(4));

        var result = await _manager.AddAsync(_accountId, _profileId, _channel.Id, "someone-elses-programme");

        result.Outcome.Should().Be(AddReminderOutcome.NotFound);
        await _reminders.DidNotReceive().AddOrGetAsync(Arg.Any<ProgramReminder>());
    }

    [Fact]
    public async Task A_radio_station_or_an_unknown_channel_is_not_found()
    {
        var program = Program("Morning Show", Now.AddHours(4));
        _channel.Kind = IptvChannelKind.Radio;

        (await _manager.AddAsync(_accountId, _profileId, _channel.Id, program.Id)).Outcome.Should().Be(AddReminderOutcome.NotFound);
        (await _manager.AddAsync(_accountId, _profileId, Guid.NewGuid(), program.Id)).Outcome.Should().Be(AddReminderOutcome.NotFound);
    }

    [Fact]
    public async Task A_programme_that_has_started_takes_no_reminder()
    {
        var program = Program("News", Now.AddMinutes(-5));

        (await _manager.AddAsync(_accountId, _profileId, _channel.Id, program.Id)).Outcome.Should().Be(AddReminderOutcome.AlreadyStarted);
        await _reminders.DidNotReceive().AddOrGetAsync(Arg.Any<ProgramReminder>());
    }

    [Fact]
    public async Task Removing_a_reminder_tells_the_profile_only_when_one_went()
    {
        var reminderId = Guid.NewGuid();
        _reminders.DeleteAsync(_profileId, reminderId).Returns(true);

        (await _manager.RemoveAsync(_profileId, reminderId)).Should().BeTrue();
        (await _manager.RemoveAsync(_profileId, Guid.NewGuid())).Should().BeFalse();

        await _notifier.Received(1).NotifyProgramRemindersUpdatedAsync(_profileId);
    }

    [Fact]
    public async Task Due_reminders_go_to_their_profile_once_and_ended_programmes_are_marked_without_a_message()
    {
        var due = Reminder("The Simpsons", Now.AddMinutes(2));
        var ended = Reminder("Yesterday's film", Now.AddHours(-3));
        _reminders.ListUnsentStartingByAsync(Now + ProgramReminderManager.Lead).Returns(new List<ProgramReminder> { due, ended });

        var sent = await _manager.SendDueAsync();

        sent.Should().Be(1);
        await _notifier.Received(1).NotifyProgramReminderDueAsync(_profileId, Arg.Is<ProgramReminderVM>(r => r.Id == due.Id && r.Title == "The Simpsons" && r.Channel.ChannelNumber == "2.1"));
        await _notifier.DidNotReceive().NotifyProgramReminderDueAsync(Arg.Any<Guid>(), Arg.Is<ProgramReminderVM>(r => r.Id == ended.Id));
        await _reminders.Received(1).MarkNotifiedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(due.Id) && ids.Contains(ended.Id)), Now);
        await _reminders.Received(1).DeleteEndedBeforeAsync(Now - ProgramReminderManager.KeptAfterEnd);
    }

    [Fact]
    public async Task A_reminder_on_a_channel_an_admin_has_since_hidden_is_not_sent()
    {
        var due = Reminder("The Simpsons", Now.AddMinutes(1));
        _channel.IsHiddenByAdmin = true;
        _reminders.ListUnsentStartingByAsync(Arg.Any<DateTime>()).Returns(new List<ProgramReminder> { due });

        (await _manager.SendDueAsync()).Should().Be(0);
        await _notifier.DidNotReceive().NotifyProgramReminderDueAsync(Arg.Any<Guid>(), Arg.Any<ProgramReminderVM>());
        await _reminders.Received(1).MarkNotifiedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Now);
    }

    [Fact]
    public async Task With_nothing_due_nothing_is_marked()
    {
        _reminders.ListUnsentStartingByAsync(Arg.Any<DateTime>()).Returns(new List<ProgramReminder>());

        (await _manager.SendDueAsync()).Should().Be(0);
        await _reminders.DidNotReceive().MarkNotifiedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task The_list_is_the_profile_reminders_with_their_channels()
    {
        _reminders.ListEndingAfterAsync(_profileId, Now).Returns(new List<ProgramReminder> { Reminder("The Simpsons", Now.AddHours(1)) });

        var listed = await _manager.ListAsync(_profileId);

        listed.Should().ContainSingle().Which.Channel.Name.Should().Be("FOX");
    }

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }
}
