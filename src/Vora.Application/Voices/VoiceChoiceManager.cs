using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Voices;

public interface IVoiceChoiceManager
{
    Task<VoiceChoices> InUseAsync(Guid? profileId);
    Task<VoiceChoicesVM> GetDefaultsAsync();
    Task<VoiceChoicesVM> SaveDefaultsAsync(VoiceChoices choices);
    Task<VoiceChoicesVM> GetForProfileAsync(Guid profileId);
    Task<VoiceChoicesVM> SaveForProfileAsync(Guid profileId, VoiceChoices choices);
}

public sealed class VoiceChoiceManager(IUserRepository users, ISystemSettingsRepository settingsRepository) : IVoiceChoiceManager
{
    public async Task<VoiceChoices> InUseAsync(Guid? profileId)
    {
        var server = await ServerAsync();
        var profile = profileId is { } id ? await users.GetProfileByIdAsync(id) : null;
        return profile is null ? server : VoiceChoices.Of(profile).Over(server);
    }

    public async Task<VoiceChoicesVM> GetDefaultsAsync() =>
        new(VoiceChoices.Of(await settingsRepository.GetSettingsAsync()), VoiceChoices.BuiltIn);

    public async Task<VoiceChoicesVM> SaveDefaultsAsync(VoiceChoices choices)
    {
        var settings = await settingsRepository.GetSettingsForUpdateAsync();
        choices.Checked().StoreIn(settings);
        await settingsRepository.SaveChangesAsync();
        return new VoiceChoicesVM(VoiceChoices.Of(settings), VoiceChoices.BuiltIn);
    }

    public async Task<VoiceChoicesVM> GetForProfileAsync(Guid profileId) =>
        new(VoiceChoices.Of(await ProfileAsync(profileId)), await ServerAsync());

    public async Task<VoiceChoicesVM> SaveForProfileAsync(Guid profileId, VoiceChoices choices)
    {
        var picked = choices.Checked();
        var profile = await ProfileAsync(profileId);
        picked.StoreIn(profile);
        await users.UpdateProfileAsync(profile);
        return new VoiceChoicesVM(VoiceChoices.Of(profile), await ServerAsync());
    }

    private async Task<VoiceChoices> ServerAsync() =>
        VoiceChoices.Of(await settingsRepository.GetSettingsAsync()).Over(VoiceChoices.BuiltIn);

    private async Task<UserProfile> ProfileAsync(Guid profileId) =>
        await users.GetProfileByIdAsync(profileId) ?? throw new KeyNotFoundException("Profile not found.");
}
