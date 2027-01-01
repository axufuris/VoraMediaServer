using Microsoft.Extensions.DependencyInjection;
using Vora.Application.Backups;
using Vora.Application.Backups.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Settings.Schedules;
using Vora.Application.Settings.ViewModels;
using Vora.Application.Users.AccessHours;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Settings.Schedules;

public class ScheduleZoneTests
{
    private const string Chicago = "America/Chicago";
    private const string NewYork = "America/New_York";
    private const string Phoenix = "America/Phoenix";
    private const string Auckland = "Pacific/Auckland";

    private static readonly DateTime Winter = new(2027, 1, 4, 18, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Summer = new(2027, 7, 5, 18, 0, 0, DateTimeKind.Utc);

    private static ScheduleView As(string? viewer, string server = "UTC", DateTime? now = null) =>
        ScheduleView.Of(server, viewer == null ? null : TimeZoneInfo.FindSystemTimeZoneById(viewer), now ?? Winter);

    private static ProfileAccessSchedule Block(DayOfWeek day, int start, int end, string zone = Chicago) =>
        new() { DayOfWeek = day, StartTime = TimeSpan.FromHours(start), EndTime = TimeSpan.FromHours(end), TimeZone = zone };

    private static ProfileScheduleVM Show(ProfileAccessSchedule block, ScheduleView view) => ScheduleBlocks.Show(block.DayOfWeek, block.StartTime, block.EndTime, block.TimeZone, view);

    [Theory]
    [InlineData(Chicago, 1, "08:00", "20:00")]
    [InlineData(NewYork, 1, "09:00", "21:00")]
    [InlineData(Auckland, 2, "03:00", "15:00")]
    [InlineData(null, 1, "14:00", "02:00")]
    public void A_block_is_shown_in_the_time_zone_of_whoever_looks(string? viewer, int day, string start, string end) =>
        Show(Block(DayOfWeek.Monday, 8, 20), As(viewer)).Should().BeEquivalentTo(new ProfileScheduleVM { DayOfWeek = day, StartTime = start, EndTime = end, TimeZone = Chicago });

    [Fact]
    public void A_place_without_summer_time_sees_the_hour_move()
    {
        Show(Block(DayOfWeek.Monday, 8, 20), As(Phoenix)).StartTime.Should().Be("07:00");
        Show(Block(DayOfWeek.Monday, 8, 20), As(Phoenix, now: Summer)).StartTime.Should().Be("06:00");
    }

    [Fact]
    public void A_whole_day_stays_a_whole_day_elsewhere()
    {
        var day = new ProfileAccessSchedule { DayOfWeek = DayOfWeek.Saturday, StartTime = TimeSpan.Zero, EndTime = new TimeSpan(23, 59, 0), TimeZone = Chicago };

        Show(day, As(Chicago)).EndTime.Should().Be("23:59");
        Show(day, As("America/Menominee")).EndTime.Should().Be("23:59");
        Show(day, As(NewYork)).Should().BeEquivalentTo(new { DayOfWeek = 6, StartTime = "01:00", EndTime = "01:00" });
        Show(day, As("America/Los_Angeles")).Should().BeEquivalentTo(new { DayOfWeek = 5, StartTime = "22:00", EndTime = "22:00" });
    }

    [Theory]
    [InlineData(NewYork)]
    [InlineData(Auckland)]
    [InlineData("Asia/Kolkata")]
    [InlineData(null)]
    public void Blocks_sent_back_as_shown_stay_as_they_were_set(string? viewer)
    {
        var saved = new List<ProfileAccessSchedule> { Block(DayOfWeek.Saturday, 20, 2), Block(DayOfWeek.Monday, 8, 20), Block(DayOfWeek.Tuesday, 8, 20, "") };
        var view = As(viewer);

        var read = ScheduleBlocks.Read(Guid.NewGuid(), saved.Select(block => Show(block, view)).ToList(), saved, view);

        read.Should().BeEquivalentTo(saved, options => options.Including(b => b.DayOfWeek).Including(b => b.StartTime).Including(b => b.EndTime).Including(b => b.TimeZone));
    }

    [Fact]
    public void Only_the_block_that_was_changed_becomes_the_senders()
    {
        var saved = new List<ProfileAccessSchedule> { Block(DayOfWeek.Monday, 8, 20), Block(DayOfWeek.Tuesday, 8, 20) };
        var view = As(NewYork);
        var sent = saved.Select(block => Show(block, view)).ToList();
        sent[1].EndTime = "22:00";

        var read = ScheduleBlocks.Read(Guid.NewGuid(), sent, saved, view);

        read[0].Should().BeEquivalentTo(new { TimeZone = Chicago, StartTime = TimeSpan.FromHours(8) });
        read[1].Should().BeEquivalentTo(new { TimeZone = NewYork, StartTime = TimeSpan.FromHours(9), EndTime = TimeSpan.FromHours(22) });
    }

    private static (SystemSettingsManager Manager, ServerSetting Saved, ISystemSettingsRepository Repository) Manager(string? viewer, params IVoraPlugin[] plugins)
    {
        var saved = new ServerSetting { ScheduleTimeZone = "UTC" };
        var repository = Substitute.For<ISystemSettingsRepository>();
        repository.GetSettingsAsync().Returns(saved);
        repository.GetSettingsForUpdateAsync().Returns(saved);
        repository.GetServerSettingsVMAsync().Returns(_ => ServerSettingsVM.Projection.Compile()(saved));
        var zone = Substitute.For<IViewerTimeZone>();
        zone.Zone.Returns(viewer == null ? null : TimeZoneInfo.FindSystemTimeZoneById(viewer));
        return (new SystemSettingsManager(repository, plugins, new ServiceCollection().BuildServiceProvider(), new ScheduleViewer(repository, zone, TimeProvider.System)), saved, repository);
    }

    [Fact]
    public async Task A_nightly_time_is_saved_in_the_admins_zone_and_the_others_stay()
    {
        var (manager, saved, _) = Manager(Phoenix);
        var shown = await manager.GetServerSettingsAsync();
        shown.NightlyScanTime.Should().Be("19:00");
        shown.TimeZonesBySchedule[ServerSchedules.NightlyScan].Should().Be("UTC");

        shown.NightlyScanTime = "02:00";
        await manager.UpdateServerSettingsAsync(shown);

        saved.NightlyScanTime.Should().Be(TimeSpan.FromHours(2));
        saved.ZoneOf(ServerSchedules.NightlyScan).Id.Should().Be(Phoenix);
        saved.DetectionScheduleTime.Should().Be(TimeSpan.FromHours(3));
        saved.TimeZonesBySchedule.Should().ContainSingle();
        (await manager.GetServerSettingsAsync()).NightlyScanTime.Should().Be("02:00");
        saved.NowFor(ServerSchedules.NightlyScan, Winter).Hour.Should().Be(11);
    }

    [Fact]
    public async Task Changing_the_servers_zone_moves_only_what_has_none_of_its_own()
    {
        var (manager, saved, _) = Manager(Phoenix);
        var shown = await manager.GetServerSettingsAsync();
        shown.NightlyScanTime = "02:00";
        shown.ScheduleTimeZone = "Asia/Kolkata";
        await manager.UpdateServerSettingsAsync(shown);

        saved.ZoneOf(ServerSchedules.NightlyScan).Id.Should().Be(Phoenix);
        saved.ZoneOf(ServerSchedules.Detection).Id.Should().Be("Asia/Kolkata");
        saved.DetectionScheduleTime.Should().Be(TimeSpan.FromHours(3));
    }

    [Fact]
    public async Task The_mixes_take_the_zone_of_whoever_picks_when_they_are_made()
    {
        var (manager, saved, _) = Manager(Chicago);
        var shown = await manager.GetServerSettingsAsync();
        await manager.UpdateServerSettingsAsync(shown);
        saved.TimeZonesBySchedule.Should().BeEmpty();

        shown.DailyMixSchedule = "DailyMidnight";
        await manager.UpdateServerSettingsAsync(shown);
        saved.ZoneOf(ServerSchedules.MusicMixes).Id.Should().Be(Chicago);
    }

    [Fact]
    public async Task The_mixes_can_keep_their_hour_and_move_to_the_senders_zone()
    {
        var (manager, saved, _) = Manager(Chicago);
        var shown = await manager.GetServerSettingsAsync();
        shown.TimeZonesBySchedule[ServerSchedules.MusicMixes] = NewYork;
        await manager.UpdateServerSettingsAsync(shown);
        saved.TimeZonesBySchedule.Should().BeEmpty();

        shown.TimeZonesBySchedule[ServerSchedules.MusicMixes] = Chicago;
        await manager.UpdateServerSettingsAsync(shown);
        saved.ZoneOf(ServerSchedules.MusicMixes).Id.Should().Be(Chicago);
    }

    [Fact]
    public async Task A_plugins_time_follows_the_same_rule()
    {
        var plugin = Substitute.For<IVoraPlugin>();
        plugin.Id.Returns("overlays");
        plugin.GetSettingDefinitions().Returns([new PluginSettingDefinitionDto { Key = "schedule_time", Type = "time", DefaultValue = "03:00" }]);
        var (manager, _, repository) = Manager(Phoenix, plugin);
        repository.GetAllPluginSettingsAsync("overlays").Returns([]);
        repository.GetPluginSettingAsync("overlays", Arg.Any<string>()).Returns((string?)null);

        (await manager.GetPluginSettingsAsync("overlays")).Last().Should().BeEquivalentTo(new { Value = "20:00", TimeZone = "UTC" });

        await manager.UpdatePluginSettingsAsync("overlays", new Dictionary<string, string> { ["schedule_time"] = "20:00" });
        await repository.DidNotReceive().SetPluginSettingAsync("overlays", Arg.Any<string>(), Arg.Any<string>());

        await manager.UpdatePluginSettingsAsync("overlays", new Dictionary<string, string> { ["schedule_time"] = "01:00" });
        await repository.Received(1).SetPluginSettingAsync("overlays", "schedule_time", "01:00");
        await repository.Received(1).SetPluginSettingAsync("overlays", "schedule_time_time_zone", Phoenix);
    }

    private static BackupSettings Backup(BackupCadence cadence, int hour, int dayOfMonth = 1) =>
        new() { AutoBackupEnabled = true, Cadence = cadence, Hour = hour, DayOfWeek = DayOfWeek.Sunday, DayOfMonth = dayOfMonth, TimeZone = Chicago };

    private static BackupSettingsVM Shown(BackupSettings settings, ScheduleView view) => BackupSettingsMapper.ToVM(settings, "/backups", [], view);

    [Fact]
    public void A_weekly_backup_can_be_on_another_day_elsewhere_and_still_runs_when_it_was_set()
    {
        var saved = Backup(BackupCadence.Weekly, 23);
        var view = As(NewYork);
        var shown = Shown(saved, view);

        shown.Should().BeEquivalentTo(new { Hour = 0, DayOfWeek = "Monday", ScheduleTimeZone = NewYork, SetInTimeZone = Chicago });
        BackupSettingsMapper.FromVM(shown, saved, [], view).Should().BeEquivalentTo(new { Hour = 23, DayOfWeek = DayOfWeek.Sunday, TimeZone = Chicago });

        shown.Hour = 1;
        BackupSettingsMapper.FromVM(shown, saved, [], view).Should().BeEquivalentTo(new { Hour = 1, DayOfWeek = DayOfWeek.Monday, TimeZone = NewYork });
    }

    [Fact]
    public void A_monthly_backup_that_has_no_day_number_elsewhere_is_shown_where_it_was_set()
    {
        var saved = Backup(BackupCadence.Monthly, 0);
        var view = As("America/Los_Angeles");
        var shown = Shown(saved, view);
        shown.Should().BeEquivalentTo(new { Hour = 0, DayOfMonth = 1, ScheduleTimeZone = Chicago });

        shown.Hour = 2;
        BackupSettingsMapper.FromVM(shown, saved, [], view).Should().BeEquivalentTo(new { Hour = 2, DayOfMonth = 1, TimeZone = Chicago });
    }

    [Fact]
    public void Switching_the_cadence_takes_the_day_as_it_was_picked()
    {
        var saved = Backup(BackupCadence.Daily, 23);
        var view = As(NewYork);
        var shown = Shown(saved, view);
        shown.Cadence = "Monthly";

        BackupSettingsMapper.FromVM(shown, saved, [], view).Should().BeEquivalentTo(new { Hour = 0, DayOfMonth = 1, TimeZone = NewYork });
    }

    [Fact]
    public void A_time_moved_to_another_zone_counts_as_a_new_time()
    {
        var gate = new DailyScheduleGate();
        gate.IsDue(TimeSpan.FromHours(2), new DateTime(2027, 1, 5, 1, 0, 0), "UTC").Should().BeFalse();
        gate.MarkRan(new DateTime(2027, 1, 5, 2, 0, 0));

        gate.IsDue(TimeSpan.FromHours(2), new DateTime(2027, 1, 4, 20, 0, 0), Chicago).Should().BeFalse();
        gate.IsDue(TimeSpan.FromHours(2), new DateTime(2027, 1, 5, 2, 0, 0), Chicago).Should().BeTrue();
    }
}
