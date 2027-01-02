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
    public void WhatCountsWhereNobodyPickedAVoice() =>
        VoiceChoices.BuiltIn.Should().Be(new VoiceChoices("bella", "bella", "michael", 1));

    [Fact]
    public async Task AProfileFollowsTheServerUntilItPicksAVoice()
    {
        (await _choices.InUseAsync(_profile.Id)).Should().Be(VoiceChoices.BuiltIn);

        await _choices.SaveDefaultsAsync(new VoiceChoices(null, "emma", "fable"));
        (await _choices.InUseAsync(_profile.Id)).Should().Be(new VoiceChoices("bella", "emma", "fable", 1));

        await _choices.SaveForProfileAsync(_profile.Id, new VoiceChoices(null, "puck", " "));
        (await _choices.InUseAsync(_profile.Id)).Should().Be(new VoiceChoices("bella", "puck", "fable", 1));
        (await _choices.InUseAsync(null)).Should().Be(new VoiceChoices("bella", "emma", "fable", 1));
        (await _choices.GetForProfileAsync(_profile.Id)).Should().Be(new VoiceChoicesVM(new VoiceChoices(null, "puck", null), new VoiceChoices("bella", "emma", "fable", 1)));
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

    [Fact]
    public async Task ASpeedIsKeptUntilAnotherOneIsPicked()
    {
        await _choices.SaveForProfileAsync(_profile.Id, new VoiceChoices(null, null, null, 1.5));

        var saved = await _choices.SaveForProfileAsync(_profile.Id, new VoiceChoices(null, "puck", null));

        saved.Chosen.Should().Be(new VoiceChoices(null, "puck", null, 1.5));
        (await _choices.InUseAsync(_profile.Id)).Speed.Should().Be(1.5);
        (await _choices.SaveForProfileAsync(_profile.Id, new VoiceChoices(null, null, null, 1))).Chosen.Speed.Should().Be(1);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(2.5)]
    [InlineData(double.NaN)]
    public async Task RefusesASpeedTheAppsDoNotOffer(double speed)
    {
        var save = () => _choices.SaveForProfileAsync(_profile.Id, new VoiceChoices(null, "puck", null, speed));

        await save.Should().ThrowAsync<ArgumentException>();
        _profile.ComicVoice.Should().BeNull();
    }

    [Fact]
    public async Task TheServerKeepsNoSpeedOfItsOwn() =>
        (await _choices.SaveDefaultsAsync(new VoiceChoices(null, "bella", null, 1.5))).Chosen.Should().Be(new VoiceChoices(null, "bella", null));
}
