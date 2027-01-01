using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Voices;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Tests.Voices;

public class VoiceChoiceManagerTests
{
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly ServerSetting _server = new();
    private readonly UserProfile _profile = new() { Id = Guid.NewGuid(), Name = "Reader" };
    private readonly VoiceChoiceManager _choices;

    public VoiceChoiceManagerTests()
    {
        _settings.GetSettingsAsync().Returns(_server);
        _settings.GetSettingsForUpdateAsync().Returns(_server);
        _users.GetProfileByIdAsync(_profile.Id).Returns(_profile);
        _choices = new VoiceChoiceManager(_users, _settings);
    }

    [Fact]
    public async Task AProfileFollowsTheServerUntilItPicksAVoice()
    {
        (await _choices.InUseAsync(_profile.Id)).Should().Be(VoiceChoices.BuiltIn);

        await _choices.SaveDefaultsAsync(new VoiceChoices(null, "bella", "fable"));
        (await _choices.InUseAsync(_profile.Id)).Should().Be(new VoiceChoices("heart", "bella", "fable"));

        await _choices.SaveForProfileAsync(_profile.Id, new VoiceChoices(null, "puck", " "));
        (await _choices.InUseAsync(_profile.Id)).Should().Be(new VoiceChoices("heart", "puck", "fable"));
        (await _choices.InUseAsync(null)).Should().Be(new VoiceChoices("heart", "bella", "fable"));
        (await _choices.GetForProfileAsync(_profile.Id)).Should().Be(new VoiceChoicesVM(new VoiceChoices(null, "puck", null), new VoiceChoices("heart", "bella", "fable")));
    }

    [Fact]
    public async Task AVoiceThatIsNoLongerThereIsPassedOver()
    {
        _server.DefaultComicVoice = "gone";
        _profile.ComicNarratorVoice = "gone";

        (await _choices.InUseAsync(_profile.Id)).Should().Be(VoiceChoices.BuiltIn);
    }

    [Fact]
    public async Task RefusesAVoiceItDoesNotHave()
    {
        var save = () => _choices.SaveForProfileAsync(_profile.Id, new VoiceChoices("nobody", "puck", null));

        await save.Should().ThrowAsync<ArgumentException>();
        _profile.ComicVoice.Should().BeNull();
    }
}
