using Vora.Application.Analysis;
using Vora.Application.Settings;
using Vora.Application.Templates;
using Vora.Application.Users;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Templates;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Tests.Templates;

public class ClientTemplateManagerTests
{
    private readonly IClientTemplateRegistry _registry;
    private readonly IClientTemplateBundleLoader _bundles;
    private readonly ITemplateSharingStore _sharing = Substitute.For<ITemplateSharingStore>();
    private readonly IClientTemplateScheduleManager _schedules;
    private readonly ISystemSettingsRepository _settings;
    private readonly IUserRepository _users;
    private readonly IClientNotifier _notifier;
    private readonly ClientTemplateManager _manager;

    public ClientTemplateManagerTests()
    {
        _registry = Substitute.For<IClientTemplateRegistry>();
        _bundles = Substitute.For<IClientTemplateBundleLoader>();
        _schedules = Substitute.For<IClientTemplateScheduleManager>();
        _settings = Substitute.For<ISystemSettingsRepository>();
        _users = Substitute.For<IUserRepository>();
        _notifier = Substitute.For<IClientNotifier>();

        // Common defaults: vora-cinema is the default fallback id
        _registry.Exists("vora-cinema").Returns(true);
        _settings.GetSettingsAsync().Returns(new ServerSetting { DefaultClientTemplateId = "vora-cinema" });

        _sharing.Get(Arg.Any<string>()).Returns(TemplateSharing.WithEveryone);

        _manager = new ClientTemplateManager(_registry, _bundles, _sharing, _schedules, _settings, _users, _notifier);
    }

    private static UserProfile MakeProfile(
        Guid id,
        string? clientTemplateId = null,
        string? scheduleOverrideTemplateId = null,
        Guid? scheduleOverrideScheduleId = null)
    {
        return new UserProfile
        {
            Id = id,
            Name = "p",
            UserId = Guid.NewGuid(),
            ClientTemplateId = clientTemplateId,
            ScheduleOverrideTemplateId = scheduleOverrideTemplateId,
            ScheduleOverrideScheduleId = scheduleOverrideScheduleId
        };
    }

    private static ClientTemplateSchedule MakeSchedule(string templateId, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        TemplateId = templateId,
        Name = "Holiday window",
        StartsAtUtc = DateTime.UtcNow.AddDays(-1),
        EndsAtUtc = DateTime.UtcNow.AddDays(1),
        Priority = 0,
        Enabled = true
    };

    // ---------- GetActiveAsync resolution chain ----------

    [Fact]
    public async Task GetActiveAsync_returns_server_default_when_no_schedule_and_no_profile_template()
    {
        var profileId = Guid.NewGuid();
        _users.GetProfileByIdAsync(profileId).Returns(MakeProfile(profileId));
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([]);

        var result = await _manager.GetActiveAsync(profileId);

        result.TemplateId.Should().Be("vora-cinema");
        result.Source.Should().Be(ActiveTemplateSource.Default);
        result.Schedule.Should().BeNull();
    }

    [Fact]
    public async Task GetActiveAsync_falls_back_to_vora_cinema_when_settings_default_is_unknown_template()
    {
        var profileId = Guid.NewGuid();
        _users.GetProfileByIdAsync(profileId).Returns(MakeProfile(profileId));
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([]);
        _settings.GetSettingsAsync().Returns(new ServerSetting { DefaultClientTemplateId = "unknown-template" });
        _registry.Exists("unknown-template").Returns(false);

        var result = await _manager.GetActiveAsync(profileId);

        result.TemplateId.Should().Be("vora-cinema");
        result.Source.Should().Be(ActiveTemplateSource.Default);
    }

    [Fact]
    public async Task GetActiveAsync_returns_profile_template_when_set_and_no_schedule()
    {
        var profileId = Guid.NewGuid();
        _registry.Exists("vora-noir").Returns(true);
        _users.GetProfileByIdAsync(profileId).Returns(MakeProfile(profileId, clientTemplateId: "vora-noir"));
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([]);

        var result = await _manager.GetActiveAsync(profileId);

        result.TemplateId.Should().Be("vora-noir");
        result.Source.Should().Be(ActiveTemplateSource.Profile);
    }

    [Fact]
    public async Task GetActiveAsync_falls_back_to_default_when_profile_template_is_unknown()
    {
        var profileId = Guid.NewGuid();
        _registry.Exists("missing-id").Returns(false);
        _users.GetProfileByIdAsync(profileId).Returns(MakeProfile(profileId, clientTemplateId: "missing-id"));
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([]);

        var result = await _manager.GetActiveAsync(profileId);

        result.TemplateId.Should().Be("vora-cinema");
        result.Source.Should().Be(ActiveTemplateSource.Default);
    }

    [Fact]
    public async Task GetActiveAsync_returns_schedule_template_when_schedule_active_and_no_override()
    {
        var profileId = Guid.NewGuid();
        var schedule = MakeSchedule("vora-velvet");
        _registry.Exists("vora-velvet").Returns(true);
        _users.GetProfileByIdAsync(profileId).Returns(MakeProfile(profileId, clientTemplateId: "vora-noir"));
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([schedule]);

        var result = await _manager.GetActiveAsync(profileId);

        result.TemplateId.Should().Be("vora-velvet");
        result.Source.Should().Be(ActiveTemplateSource.Schedule);
        result.Schedule.Should().NotBeNull();
        result.Schedule!.Id.Should().Be(schedule.Id);
    }

    [Fact]
    public async Task GetActiveAsync_returns_override_when_profile_overrides_the_active_schedule()
    {
        var profileId = Guid.NewGuid();
        var schedule = MakeSchedule("vora-velvet");
        _registry.Exists("vora-velvet").Returns(true);
        _registry.Exists("vora-aurora").Returns(true);

        _users.GetProfileByIdAsync(profileId).Returns(MakeProfile(
            profileId,
            scheduleOverrideTemplateId: "vora-aurora",
            scheduleOverrideScheduleId: schedule.Id));
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([schedule]);

        var result = await _manager.GetActiveAsync(profileId);

        result.TemplateId.Should().Be("vora-aurora");
        result.Source.Should().Be(ActiveTemplateSource.Override);
        result.Schedule!.Id.Should().Be(schedule.Id);
    }

    [Fact]
    public async Task GetActiveAsync_ignores_override_when_pointing_at_a_different_schedule()
    {
        // Override is stale (points to a previous schedule id).
        var profileId = Guid.NewGuid();
        var currentSchedule = MakeSchedule("vora-velvet");
        var oldScheduleId = Guid.NewGuid();

        _registry.Exists("vora-velvet").Returns(true);
        _registry.Exists("vora-aurora").Returns(true);
        _users.GetProfileByIdAsync(profileId).Returns(MakeProfile(
            profileId,
            scheduleOverrideTemplateId: "vora-aurora",
            scheduleOverrideScheduleId: oldScheduleId));
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([currentSchedule]);

        var result = await _manager.GetActiveAsync(profileId);

        result.TemplateId.Should().Be("vora-velvet");
        result.Source.Should().Be(ActiveTemplateSource.Schedule);
    }

    [Fact]
    public async Task GetActiveAsync_ignores_override_when_override_template_is_unknown()
    {
        var profileId = Guid.NewGuid();
        var schedule = MakeSchedule("vora-velvet");
        _registry.Exists("vora-velvet").Returns(true);
        _registry.Exists("missing-template").Returns(false);

        _users.GetProfileByIdAsync(profileId).Returns(MakeProfile(
            profileId,
            scheduleOverrideTemplateId: "missing-template",
            scheduleOverrideScheduleId: schedule.Id));
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([schedule]);

        var result = await _manager.GetActiveAsync(profileId);

        result.TemplateId.Should().Be("vora-velvet");
        result.Source.Should().Be(ActiveTemplateSource.Schedule);
    }

    [Fact]
    public async Task GetActiveAsync_returns_default_when_profile_is_null_and_no_schedule()
    {
        var profileId = Guid.NewGuid();
        _users.GetProfileByIdAsync(profileId).Returns((UserProfile?)null);
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([]);

        var result = await _manager.GetActiveAsync(profileId);

        result.Source.Should().Be(ActiveTemplateSource.Default);
        result.TemplateId.Should().Be("vora-cinema");
    }

    [Fact]
    public async Task GetActiveAsync_returns_schedule_when_profile_is_null_and_schedule_active()
    {
        var profileId = Guid.NewGuid();
        var schedule = MakeSchedule("vora-velvet");
        _registry.Exists("vora-velvet").Returns(true);
        _users.GetProfileByIdAsync(profileId).Returns((UserProfile?)null);
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([schedule]);

        var result = await _manager.GetActiveAsync(profileId);

        result.Source.Should().Be(ActiveTemplateSource.Schedule);
        result.TemplateId.Should().Be("vora-velvet");
    }

    // ---------- SetActiveAsync semantics ----------

    [Fact]
    public async Task SetActiveAsync_throws_for_unknown_template_id()
    {
        _registry.Exists("nope").Returns(false);

        var act = async () => await _manager.SetActiveAsync(Guid.NewGuid(), "nope");

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*Unknown*");
    }

    [Fact]
    public async Task SetActiveAsync_throws_for_empty_template_id()
    {
        var act = async () => await _manager.SetActiveAsync(Guid.NewGuid(), "   ");
        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*required*");
    }

    [Fact]
    public async Task SetActiveAsync_throws_when_profile_not_found()
    {
        _registry.Exists("vora-noir").Returns(true);
        _users.GetProfileByIdAsync(Arg.Any<Guid>()).Returns((UserProfile?)null);

        var act = async () => await _manager.SetActiveAsync(Guid.NewGuid(), "vora-noir");

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Profile not found*");
    }

    [Fact]
    public async Task SetActiveAsync_sets_profile_template_when_no_active_schedule()
    {
        var profileId = Guid.NewGuid();
        var profile = MakeProfile(profileId);
        _registry.Exists("vora-noir").Returns(true);
        _users.GetProfileByIdAsync(profileId).Returns(profile);
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([]);

        var response = await _manager.SetActiveAsync(profileId, "vora-noir");

        response.TemplateId.Should().Be("vora-noir");
        response.Source.Should().Be(ActiveTemplateSource.Profile);
        profile.ClientTemplateId.Should().Be("vora-noir");
        profile.ScheduleOverrideTemplateId.Should().BeNull();
        profile.ScheduleOverrideScheduleId.Should().BeNull();
    }

    [Fact]
    public async Task SetActiveAsync_records_override_when_picking_different_template_during_active_schedule()
    {
        var profileId = Guid.NewGuid();
        var profile = MakeProfile(profileId);
        _registry.Exists("vora-velvet").Returns(true);
        var schedule = MakeSchedule("vora-velvet");
        _registry.Exists("vora-aurora").Returns(true);
        _users.GetProfileByIdAsync(profileId).Returns(profile);
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([schedule]);

        var response = await _manager.SetActiveAsync(profileId, "vora-aurora");

        response.Source.Should().Be(ActiveTemplateSource.Override);
        profile.ScheduleOverrideTemplateId.Should().Be("vora-aurora");
        profile.ScheduleOverrideScheduleId.Should().Be(schedule.Id);
    }

    [Fact]
    public async Task SetActiveAsync_clears_override_when_picking_schedule_template()
    {
        var profileId = Guid.NewGuid();
        var schedule = MakeSchedule("vora-velvet");
        var profile = MakeProfile(
            profileId,
            scheduleOverrideTemplateId: "vora-aurora",
            scheduleOverrideScheduleId: schedule.Id);
        _registry.Exists("vora-velvet").Returns(true);
        _users.GetProfileByIdAsync(profileId).Returns(profile);
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([schedule]);

        var response = await _manager.SetActiveAsync(profileId, "vora-velvet");

        response.Source.Should().Be(ActiveTemplateSource.Schedule);
        profile.ScheduleOverrideTemplateId.Should().BeNull();
        profile.ScheduleOverrideScheduleId.Should().BeNull();
    }

    // ---------- ClearActiveAsync ----------

    [Fact]
    public async Task ClearActiveAsync_returns_false_when_profile_missing()
    {
        _users.GetProfileByIdAsync(Arg.Any<Guid>()).Returns((UserProfile?)null);

        var ok = await _manager.ClearActiveAsync(Guid.NewGuid());

        ok.Should().BeFalse();
    }

    [Fact]
    public async Task ClearActiveAsync_clears_all_template_fields_and_persists()
    {
        var profileId = Guid.NewGuid();
        var profile = MakeProfile(
            profileId,
            clientTemplateId: "vora-noir",
            scheduleOverrideTemplateId: "vora-aurora",
            scheduleOverrideScheduleId: Guid.NewGuid());
        _users.GetProfileByIdAsync(profileId).Returns(profile);

        var ok = await _manager.ClearActiveAsync(profileId);

        ok.Should().BeTrue();
        profile.ClientTemplateId.Should().BeNull();
        profile.ScheduleOverrideTemplateId.Should().BeNull();
        profile.ScheduleOverrideScheduleId.Should().BeNull();
        await _users.Received(1).UpdateProfileAsync(profile);
    }

    // ---------- SetDefaultAsync ----------

    [Fact]
    public async Task SetDefaultAsync_returns_false_for_blank_template_id()
    {
        (await _manager.SetDefaultAsync("   ")).Should().BeFalse();
    }

    [Fact]
    public async Task SetDefaultAsync_returns_false_for_unknown_template_id()
    {
        _registry.Exists("missing").Returns(false);
        (await _manager.SetDefaultAsync("missing")).Should().BeFalse();
    }

    [Fact]
    public async Task SetDefaultAsync_persists_known_template_and_notifies()
    {
        _registry.Exists("vora-noir").Returns(true);
        var settings = new ServerSetting { DefaultClientTemplateId = "vora-cinema" };
        _settings.GetSettingsForUpdateAsync().Returns(settings);

        var ok = await _manager.SetDefaultAsync("vora-noir");

        ok.Should().BeTrue();
        settings.DefaultClientTemplateId.Should().Be("vora-noir");
        await _settings.Received(1).SaveChangesAsync();
        await _notifier.Received(1).NotifyClientTemplateConfigurationChangedAsync();
    }

    [Fact]
    public async Task GetActiveAsync_reports_the_revision_of_the_template_it_returns()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { DefaultClientTemplateId = "snow" });
        _registry.Exists("snow").Returns(true);
        _registry.Get("snow").Returns(new TemplateMetaVM { Id = "snow", Revision = "abc" });

        var active = await _manager.GetActiveAsync(Guid.NewGuid());

        active.Revision.Should().Be("abc");
    }

    [Fact]
    public async Task RescanBundlesAsync_tells_the_clients()
    {
        _bundles.Refresh().Returns(2);

        (await _manager.RescanBundlesAsync()).Should().Be(2);

        await _notifier.Received(1).NotifyClientTemplateConfigurationChangedAsync();
    }

    // ---------- Sharing ----------

    private void OnlyShare(string templateId, TemplateSharing sharing)
    {
        _registry.Exists(templateId).Returns(true);
        _registry.GetManifestJson(templateId).Returns("{}");
        _sharing.Get(templateId).Returns(sharing);
    }

    [Fact]
    public async Task A_template_is_offered_only_to_the_accounts_and_profiles_it_is_shared_with()
    {
        var (chosen, sibling, stranger) = (MakeProfile(Guid.NewGuid()), MakeProfile(Guid.NewGuid()), MakeProfile(Guid.NewGuid()));
        foreach (var profile in new[] { chosen, sibling, stranger }) _users.GetProfileByIdAsync(profile.Id).Returns(profile);
        OnlyShare("snow", new TemplateSharing { ProfileIds = [chosen.Id], AccountIds = [sibling.UserId] });
        _registry.GetAll().Returns([new TemplateMetaVM { Id = "snow" }]);

        (await _manager.GetAllAsync(chosen.Id)).Should().ContainSingle();
        (await _manager.GetAllAsync(sibling.Id)).Should().ContainSingle();
        (await _manager.GetAllAsync(stranger.Id)).Should().BeEmpty();
        (await _manager.GetAllAsync(null)).Should().BeEmpty();
        (await _manager.GetManifestJsonAsync(chosen.Id, "snow")).Should().NotBeNull();
        (await _manager.GetManifestJsonAsync(stranger.Id, "snow")).Should().BeNull();
        await _manager.Awaiting(m => m.SetActiveAsync(stranger.Id, "snow")).Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task A_server_admin_can_use_a_template_before_sharing_it()
    {
        var admin = MakeProfile(Guid.NewGuid(), clientTemplateId: "snow");
        admin.IsAdmin = true;
        _users.GetProfileByIdAsync(admin.Id).Returns(admin);
        _users.IsServerAdminProfileAsync(admin.Id).Returns(true);
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([]);
        OnlyShare("snow", TemplateSharing.WithNobody);

        (await _manager.GetActiveAsync(admin.Id)).TemplateId.Should().Be("snow");
    }

    [Fact]
    public async Task A_profile_keeps_its_choice_only_while_the_template_is_shared_with_it()
    {
        var profile = MakeProfile(Guid.NewGuid(), clientTemplateId: "snow");
        _users.GetProfileByIdAsync(profile.Id).Returns(profile);
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([]);
        _settings.GetSettingsAsync().Returns(new ServerSetting { DefaultClientTemplateId = "autumn" });
        OnlyShare("snow", TemplateSharing.WithNobody);
        OnlyShare("autumn", TemplateSharing.WithNobody);

        (await _manager.GetActiveAsync(profile.Id)).TemplateId.Should().Be("vora-cinema");
    }

    [Fact]
    public async Task A_schedule_reaches_the_profiles_its_template_is_shared_with_and_the_next_one_the_rest()
    {
        var (family, guest) = (MakeProfile(Guid.NewGuid()), MakeProfile(Guid.NewGuid()));
        _users.GetProfileByIdAsync(family.Id).Returns(family);
        _users.GetProfileByIdAsync(guest.Id).Returns(guest);
        _registry.Exists("vora-velvet").Returns(true);
        OnlyShare("birthday", new TemplateSharing { ProfileIds = [family.Id] });
        _schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>()).Returns([MakeSchedule("birthday"), MakeSchedule("vora-velvet")]);

        (await _manager.GetActiveAsync(family.Id)).TemplateId.Should().Be("birthday");
        (await _manager.GetActiveAsync(guest.Id)).TemplateId.Should().Be("vora-velvet");
    }
}
