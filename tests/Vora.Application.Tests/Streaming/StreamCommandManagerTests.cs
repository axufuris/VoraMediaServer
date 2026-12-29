using Vora.Application.Analysis;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Streaming;

namespace Vora.Application.Tests.Streaming;

public class StreamCommandManagerTests
{
    private readonly IStreamRepository _streams = Substitute.For<IStreamRepository>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();

    [Fact]
    public async Task A_command_goes_to_the_profile_watching_a_stream_that_is_still_playing()
    {
        var session = new StreamSession { UserId = Guid.NewGuid(), UserProfileId = Guid.NewGuid() };
        _streams.GetSessionAsync(session.Id).Returns(session);

        var sent = await new StreamCommandManager(_streams, _notifier).SendAsync(session.Id, StreamCommandManager.Stop, "Bed time");

        sent.Should().BeTrue();
        await _notifier.Received(1).NotifyStreamCommandAsync(session.UserId, session.UserProfileId, new StreamCommandMessage(session.Id.ToString(), "stop", "Bed time"));
    }

    [Fact]
    public async Task A_stream_that_ended_or_never_was_gets_no_command()
    {
        var ended = new StreamSession { UserId = Guid.NewGuid(), EndedAt = DateTime.UtcNow };
        _streams.GetSessionAsync(ended.Id).Returns(ended);
        var manager = new StreamCommandManager(_streams, _notifier);

        (await manager.SendAsync(ended.Id, StreamCommandManager.Stop, null)).Should().BeFalse();
        (await manager.SendAsync(Guid.NewGuid(), StreamCommandManager.Stop, null)).Should().BeFalse();

        await _notifier.DidNotReceiveWithAnyArgs().NotifyStreamCommandAsync(default, default, new StreamCommandMessage("", "", null));
    }

    [Fact]
    public async Task Stopping_a_stream_that_went_silent_keeps_it_from_coming_back()
    {
        var swept = new StreamSession { UserId = Guid.NewGuid(), EndedAt = DateTime.UtcNow.AddMinutes(-1) };
        _streams.GetSessionAsync(swept.Id).Returns(swept);
        var manager = new StreamCommandManager(_streams, _notifier);

        (await manager.SendAsync(swept.Id, StreamCommandManager.Stop, null)).Should().BeFalse();
        (await manager.SendAsync(swept.Id, "pause", null)).Should().BeFalse();

        await _streams.Received(1).StopVideoSessionAsync(swept.Id);
    }
}
