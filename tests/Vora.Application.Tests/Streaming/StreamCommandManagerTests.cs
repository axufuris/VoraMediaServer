using Vora.Application.Analysis;
using Vora.Application.Integrations;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Streaming;

namespace Vora.Application.Tests.Streaming;

public class StreamCommandManagerTests
{
    private readonly IStreamRepository _streams = Substitute.For<IStreamRepository>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IPlaybackWebhooks _webhooks = Substitute.For<IPlaybackWebhooks>();

    private StreamCommandManager Manager() => new(_streams, _notifier, _webhooks, new PlaybackAnnouncementGate(TimeProvider.System));

    private StreamSession Session(DateTime? endedAt = null, Guid? extraId = null)
    {
        var session = new StreamSession { UserId = Guid.NewGuid(), UserProfileId = Guid.NewGuid(), EndedAt = endedAt, ExtraId = extraId };
        _streams.GetSessionAsync(session.Id).Returns(session);
        return session;
    }

    [Fact]
    public async Task A_command_goes_to_the_profile_watching_a_stream_that_is_still_playing()
    {
        var session = Session();

        var sent = await Manager().SendAsync(session.Id, "pause", null);

        sent.Should().BeTrue();
        await _notifier.Received(1).NotifyStreamCommandAsync(session.UserId, session.UserProfileId, new StreamCommandMessage(session.Id.ToString(), "pause", null));
        await _streams.DidNotReceive().StopVideoSessionAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task Stopping_a_playing_stream_ends_it_announces_the_stop_once_and_tells_the_player()
    {
        var session = Session();
        _streams.StopVideoSessionAsync(session.Id).Returns(true);

        var stopped = await Manager().SendAsync(session.Id, StreamCommandManager.Stop, "Bed time");

        stopped.Should().BeTrue();
        await _streams.Received(1).StopVideoSessionAsync(session.Id);
        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == session.Id));
        await _notifier.Received(1).NotifyStreamCommandAsync(session.UserId, session.UserProfileId, new StreamCommandMessage(session.Id.ToString(), "stop", "Bed time"));
    }

    [Fact]
    public async Task Stopping_a_stream_that_already_ended_answers_not_found_but_still_tells_the_player_and_announces_nothing()
    {
        var swept = Session(endedAt: DateTime.UtcNow.AddMinutes(-1));
        _streams.StopVideoSessionAsync(swept.Id).Returns(false);

        var stopped = await Manager().SendAsync(swept.Id, StreamCommandManager.Stop, null);

        stopped.Should().BeFalse();
        await _streams.Received(1).StopVideoSessionAsync(swept.Id);
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _notifier.Received(1).NotifyStreamCommandAsync(swept.UserId, swept.UserProfileId, new StreamCommandMessage(swept.Id.ToString(), "stop", null));
    }

    [Fact]
    public async Task A_stream_that_ended_or_never_was_gets_no_other_command()
    {
        var ended = Session(endedAt: DateTime.UtcNow);
        var manager = Manager();

        (await manager.SendAsync(ended.Id, "pause", null)).Should().BeFalse();
        (await manager.SendAsync(Guid.NewGuid(), StreamCommandManager.Stop, null)).Should().BeFalse();
        (await manager.SendAsync(Guid.NewGuid(), "play", null)).Should().BeFalse();

        await _notifier.DidNotReceiveWithAnyArgs().NotifyStreamCommandAsync(default, default, new StreamCommandMessage("", "", null));
        await _streams.DidNotReceive().StopVideoSessionAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_trailer_is_never_ended_by_the_command_and_an_ended_one_is_not_found()
    {
        var playing = Session(extraId: Guid.NewGuid());
        var ended = Session(endedAt: DateTime.UtcNow, extraId: Guid.NewGuid());

        (await Manager().SendAsync(playing.Id, StreamCommandManager.Stop, null)).Should().BeTrue();
        (await Manager().SendAsync(ended.Id, StreamCommandManager.Stop, null)).Should().BeFalse();

        await _streams.DidNotReceive().StopVideoSessionAsync(Arg.Any<Guid>());
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }
}
