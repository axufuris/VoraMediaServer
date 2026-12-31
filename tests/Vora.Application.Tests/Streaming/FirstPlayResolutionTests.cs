using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Analysis.Results;
using Vora.Application.Devices;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Streaming;

public class FirstPlayResolutionTests
{
    private const string DeviceId = "web-1";

    private readonly IStreamRepository _repository = Substitute.For<IStreamRepository>();
    private readonly IBestPathDecisionManager _decisions = Substitute.For<IBestPathDecisionManager>();
    private readonly IMediaAnalyzerService _analyzer = Substitute.For<IMediaAnalyzerService>();
    private readonly IPartResolutionManager _resolutions = Substitute.For<IPartResolutionManager>();
    private readonly Guid _mediaId = Guid.NewGuid();
    private readonly MediaPartStreamInfoDto _part;
    private string? _decidedOn;

    public FirstPlayResolutionTests()
    {
        _part = new MediaPartStreamInfoDto
        {
            Id = Guid.NewGuid(),
            FilePath = "/m/Soulm8te (2026).mkv",
            VideoTracks = [new TrackStreamInfoDto { Id = Guid.NewGuid(), StreamIndex = 0, Codec = "hevc" }]
        };
        _repository.ResolvePlayableMediaIdAsync(_mediaId, Arg.Any<Guid?>()).Returns(_mediaId);
        _repository.GetMediaStreamInfoAsync(_mediaId).Returns(new MediaStreamInfoDto { Id = _mediaId, Parts = [_part] });
        _repository.GetClientDeviceAsync(DeviceId).Returns(new ClientDevice { DeviceId = DeviceId, LastIpAddress = "192.168.1.20", Location = ClientAddress.LocalNetwork });
        _analyzer.ReadVideoStreamsAsync(_part.FilePath, Arg.Any<CancellationToken>()).Returns([new VideoStreamFacts(0, 2560, 1440, 23.976, null)]);
        _decisions.DetermineBestPathAsync(default!, default!, default, default!).ReturnsForAnyArgs(call =>
        {
            _decidedOn = call.ArgAt<MediaStreamInfoDto>(1).Parts.Single().Resolution;
            return new StreamDecisionDto();
        });
    }

    private StreamManager Manager()
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting());
        return new StreamManager(
            _repository,
            _decisions,
            settings,
            Substitute.For<IStreamingTokenSigner>(),
            Substitute.For<IClientNotifier>(),
            Substitute.For<ITranscodeService>(),
            Options.Create(new StoragePathsOptions()),
            Substitute.For<IClientLocationResolver>(),
            _analyzer,
            Substitute.For<IHardwareCapabilityService>(),
            Substitute.For<IWatchlistManager>(),
            _resolutions,
            new PlaybackAnnouncementGate(TimeProvider.System));
    }

    [Fact]
    public async Task A_file_measured_at_its_first_play_is_named_before_the_decision()
    {
        _resolutions.FillInMissingAsync(Arg.Any<IReadOnlyCollection<Guid>?>())
            .Returns(new ResolutionsFilledIn(new Dictionary<Guid, string> { [_part.Id] = "1440p" }, 0, 0, []));

        await Manager().PreviewDecisionAsync(_mediaId, DeviceId, Guid.NewGuid(), null, MediaAccessFilter.Everything);

        await _resolutions.Received(1).FillInMissingAsync(Arg.Is<IReadOnlyCollection<Guid>?>(ids => ids != null && ids.SequenceEqual(new[] { _part.Id })));
        _decidedOn.Should().Be("1440p");
    }

    [Fact]
    public async Task A_file_named_for_its_4K_master_is_decided_on_its_measured_resolution()
    {
        _part.Resolution = "4k";
        _resolutions.FillInMissingAsync(Arg.Any<IReadOnlyCollection<Guid>?>())
            .Returns(new ResolutionsFilledIn(new Dictionary<Guid, string> { [_part.Id] = "1440p" }, 1, 0, []));

        await Manager().PreviewDecisionAsync(_mediaId, DeviceId, Guid.NewGuid(), null, MediaAccessFilter.Everything);

        _decidedOn.Should().Be("1440p");
    }

    [Fact]
    public async Task A_file_already_measured_is_not_named_again()
    {
        _part.Resolution = "1080p";
        _part.VideoTracks[0].Width = 1920;
        _part.VideoTracks[0].Height = 1080;
        _part.VideoTracks[0].FrameRate = 23.976;

        await Manager().PreviewDecisionAsync(_mediaId, DeviceId, Guid.NewGuid(), null, MediaAccessFilter.Everything);

        await _resolutions.DidNotReceiveWithAnyArgs().FillInMissingAsync(default);
        _decidedOn.Should().Be("1080p");
    }
}
