using Vora.Application.Analysis;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Templates;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Templates;

public interface IClientTemplateManager
{
    Task<IReadOnlyList<TemplateMetaVM>> GetAllAsync(Guid? profileId);
    Task<string?> GetManifestJsonAsync(Guid? profileId, string templateId);
    Task<ActiveTemplateVM> GetActiveAsync(Guid profileId);
    Task<SetActiveTemplateResponse> SetActiveAsync(Guid profileId, string templateId);
    Task<bool> ClearActiveAsync(Guid profileId);
    Task<string> GetDefaultAsync();
    /// <summary>Refuses a template that is not shared with everyone.</summary>
    Task<bool> SetDefaultAsync(string templateId);
}

public class ClientTemplateManager : IClientTemplateManager
{
    private const string FallbackTemplateId = "vora-cinema";

    private readonly IClientTemplateRegistry _registry;
    private readonly ITemplateSharingStore _sharing;
    private readonly IClientTemplateScheduleManager _scheduleManager;
    private readonly ISystemSettingsRepository _settingsRepository;
    private readonly IUserRepository _userRepository;
    private readonly IClientNotifier _notifier;

    public ClientTemplateManager(
        IClientTemplateRegistry registry,
        ITemplateSharingStore sharing,
        IClientTemplateScheduleManager scheduleManager,
        ISystemSettingsRepository settingsRepository,
        IUserRepository userRepository,
        IClientNotifier notifier)
    {
        _registry = registry;
        _sharing = sharing;
        _scheduleManager = scheduleManager;
        _settingsRepository = settingsRepository;
        _userRepository = userRepository;
        _notifier = notifier;
    }

    public async Task<IReadOnlyList<TemplateMetaVM>> GetAllAsync(Guid? profileId)
    {
        var canUse = await SharedWithAsync(profileId);
        return _registry.GetAll().Where(template => canUse(template.Id)).ToList();
    }

    public async Task<string?> GetManifestJsonAsync(Guid? profileId, string templateId) =>
        (await SharedWithAsync(profileId))(templateId) ? _registry.GetManifestJson(templateId) : null;

    public async Task<ActiveTemplateVM> GetActiveAsync(Guid profileId)
    {
        var profile = await _userRepository.GetProfileByIdAsync(profileId);
        var canUse = await SharedWithAsync(profile);
        var defaultId = await ResolveDefaultIdAsync();
        if (!canUse(defaultId)) defaultId = FallbackTemplateId;

        var schedule = (await _scheduleManager.GetActiveSchedulesAsync(DateTime.UtcNow)).FirstOrDefault(s => canUse(s.TemplateId));
        if (schedule != null)
        {
            var scheduleVM = ToScheduleVM(schedule);

            if (profile != null
                && profile.ScheduleOverrideScheduleId == schedule.Id
                && !string.IsNullOrWhiteSpace(profile.ScheduleOverrideTemplateId)
                && canUse(profile.ScheduleOverrideTemplateId!))
            {
                return new ActiveTemplateVM
                {
                    TemplateId = profile.ScheduleOverrideTemplateId!,
                    Revision = RevisionOf(profile.ScheduleOverrideTemplateId!),
                    Source = ActiveTemplateSource.Override,
                    Schedule = scheduleVM,
                };
            }

            return new ActiveTemplateVM
            {
                TemplateId = schedule.TemplateId,
                Revision = RevisionOf(schedule.TemplateId),
                Source = ActiveTemplateSource.Schedule,
                Schedule = scheduleVM,
            };
        }

        if (profile != null
            && !string.IsNullOrWhiteSpace(profile.ClientTemplateId)
            && canUse(profile.ClientTemplateId!))
        {
            return new ActiveTemplateVM
            {
                TemplateId = profile.ClientTemplateId!,
                Revision = RevisionOf(profile.ClientTemplateId!),
                Source = ActiveTemplateSource.Profile,
            };
        }

        return new ActiveTemplateVM
        {
            TemplateId = defaultId,
            Revision = RevisionOf(defaultId),
            Source = ActiveTemplateSource.Default,
        };
    }

    public async Task<SetActiveTemplateResponse> SetActiveAsync(Guid profileId, string templateId)
    {
        if (string.IsNullOrWhiteSpace(templateId)) throw new ArgumentException("TemplateId is required.");
        if (!_registry.Exists(templateId)) throw new ArgumentException($"Unknown templateId: {templateId}");

        var profile = await _userRepository.GetProfileByIdAsync(profileId)
            ?? throw new InvalidOperationException("Profile not found.");
        var canUse = await SharedWithAsync(profile);
        if (!canUse(templateId)) throw new ArgumentException($"Unknown templateId: {templateId}");

        var schedule = (await _scheduleManager.GetActiveSchedulesAsync(DateTime.UtcNow)).FirstOrDefault(s => canUse(s.TemplateId));

        ActiveTemplateSource source;
        if (schedule != null)
        {
            if (string.Equals(templateId, schedule.TemplateId, StringComparison.Ordinal))
            {
                profile.ScheduleOverrideTemplateId = null;
                profile.ScheduleOverrideScheduleId = null;
                source = ActiveTemplateSource.Schedule;
            }
            else
            {
                profile.ScheduleOverrideTemplateId = templateId;
                profile.ScheduleOverrideScheduleId = schedule.Id;
                source = ActiveTemplateSource.Override;
            }
        }
        else
        {
            profile.ClientTemplateId = templateId;
            profile.ScheduleOverrideTemplateId = null;
            profile.ScheduleOverrideScheduleId = null;
            source = ActiveTemplateSource.Profile;
        }

        await _userRepository.UpdateProfileAsync(profile);
        await _notifier.NotifyClientTemplateChangedForProfileAsync(profileId);
        return new SetActiveTemplateResponse(templateId, source);
    }

    public async Task<bool> ClearActiveAsync(Guid profileId)
    {
        var profile = await _userRepository.GetProfileByIdAsync(profileId);
        if (profile == null) return false;

        profile.ClientTemplateId = null;
        profile.ScheduleOverrideTemplateId = null;
        profile.ScheduleOverrideScheduleId = null;
        await _userRepository.UpdateProfileAsync(profile);
        await _notifier.NotifyClientTemplateChangedForProfileAsync(profileId);
        return true;
    }

    public async Task<string> GetDefaultAsync()
    {
        return await ResolveDefaultIdAsync();
    }

    public async Task<bool> SetDefaultAsync(string templateId)
    {
        if (string.IsNullOrWhiteSpace(templateId)) return false;
        if (!_registry.Exists(templateId)) return false;
        if (!IsForEveryone(templateId))
        {
            throw new TemplateEditException("Share this template with everyone first. The default is what people see until they pick a template.");
        }

        var settings = await _settingsRepository.GetSettingsForUpdateAsync();
        settings.DefaultClientTemplateId = templateId;
        await _settingsRepository.SaveChangesAsync();

        await _notifier.NotifyClientTemplateConfigurationChangedAsync();
        return true;
    }

    private async Task<Func<string, bool>> SharedWithAsync(Guid? profileId) =>
        await SharedWithAsync(profileId is { } id ? await _userRepository.GetProfileByIdAsync(id) : null);

    /// <summary>A server admin can use every template, so they can try one before sharing it.</summary>
    private async Task<Func<string, bool>> SharedWithAsync(UserProfile? profile)
    {
        var isAdmin = profile is { IsAdmin: true } && await _userRepository.IsServerAdminProfileAsync(profile.Id);
        return id => _registry.Exists(id)
            && (isAdmin || _registry.Get(id) is { IsBuiltIn: true } || _sharing.Get(id).Covers(profile?.UserId ?? Guid.Empty, profile?.Id ?? Guid.Empty));
    }

    private bool IsForEveryone(string templateId) => _registry.Get(templateId) is { IsBuiltIn: true } || _sharing.Get(templateId).Everyone;

    private string? RevisionOf(string templateId) => _registry.Get(templateId)?.Revision;

    private async Task<string> ResolveDefaultIdAsync()
    {
        var settings = await _settingsRepository.GetSettingsAsync();
        var id = settings.DefaultClientTemplateId;
        return _registry.Exists(id) ? id : FallbackTemplateId;
    }

    private TemplateScheduleVM ToScheduleVM(ClientTemplateSchedule entity) => new()
    {
        Id = entity.Id,
        TemplateId = entity.TemplateId,
        Name = entity.Name,
        StartsAtUtc = entity.StartsAtUtc,
        EndsAtUtc = entity.EndsAtUtc,
        Priority = entity.Priority,
        Enabled = entity.Enabled,
        TemplateMissing = !_registry.Exists(entity.TemplateId),
    };
}
