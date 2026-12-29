using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Devices;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Streaming;

namespace Vora.Application.Tests.Streaming;

public class WatchedWebhookTests
{
    private const double Duration = 3600;

    private readonly IStreamRepository _repository = Substitute.For<IStreamRepository>();
    private readonly IPlaybackWebhooks _webhooks = Substitute.For<IPlaybackWebhooks>();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly Guid _mediaId = Guid.NewGuid();

    private StreamManager Manager()
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        return new StreamManager(
            _repository,
            new BestPathDecisionManager(settings),
            settings,
            Substitute.For<IStreamingTokenSigner>(),
            Substitute.For<IClientNotifier>(),
            Substitute.For<ITranscodeService>(),
            Options.Create(new StoragePathsOptions()),
            Substitute.For<IClientLocationResolver>(),
            Substitute.For<IMediaAnalyzerService>(),
            Substitute.For<IHardwareCapabilityService>(),
            Substitute.For<IWatchlistManager>(),
            Substitute.For<IPartResolutionManager>(),
            playbackWebhooks: _webhooks);
    }

    private StreamSession Session(Guid? extraId = null)
    {
        var session = new StreamSession { MediaItemId = _mediaId, UserProfileId = _profileId, CurrentPosition = Duration * 0.8, ExtraId = extraId };
        _repository.GetSessionAsync(session.Id).Returns(session);
        return session;
    }

    [Fact]
    public async Task The_ping_that_makes_a_title_watched_announces_it()
    {
        var session = Session();
        _repository.UpdateUserMediaStateAsync(_profileId, _mediaId, Arg.Any<double>(), Duration).Returns(true);

        await Manager().PingSessionAsync(session.Id, Duration * 0.95, Duration, isPaused: false);

        await _webhooks.Received(1).WatchedAsync(session.Id);
    }

    [Fact]
    public async Task A_ping_on_a_title_already_watched_announces_nothing()
    {
        var session = Session();
        _repository.UpdateUserMediaStateAsync(_profileId, _mediaId, Arg.Any<double>(), Duration).Returns(false);

        await Manager().PingSessionAsync(session.Id, Duration * 0.95, Duration, isPaused: false);

        await _webhooks.DidNotReceive().WatchedAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_trailer_played_to_the_end_announces_nothing()
    {
        var session = Session(extraId: Guid.NewGuid());

        await Manager().PingSessionAsync(session.Id, Duration * 0.95, Duration, isPaused: false);

        await _webhooks.DidNotReceive().WatchedAsync(Arg.Any<Guid>());
        await _repository.DidNotReceive().UpdateUserMediaStateAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<double>(), Arg.Any<double>());
    }
}
