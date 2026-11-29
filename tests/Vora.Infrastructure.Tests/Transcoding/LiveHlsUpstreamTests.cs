using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Iptv;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Tasks;
using Vora.Application.Users;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Entities.Settings;
using Vora.Infrastructure.Transcoding;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class LiveHlsUpstreamTests : IAsyncDisposable
{
    private const int SegmentSeconds = 2;
    private const string UnansweredSegment = "v06.ts";

    private static readonly LiveVideoLimits Roku = new(["h264", "hevc"], 42, ["baseline", "main", "high"]);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-live-hls-" + Guid.NewGuid().ToString("N"));
    private readonly IIptvRepository _repository = Substitute.For<IIptvRepository>();
    private readonly TimeshiftCoordinator _coordinator = new(NullLogger<TimeshiftCoordinator>.Instance);
    private readonly TunerRegistry _tuners = new();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly CancellationTokenSource _serving = new();
    private TcpListener? _listener;
    private int _unansweredRequests;
    private DateTime? _liveSince;

    private sealed class PlainHttp : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    public LiveHlsUpstreamTests()
    {
        Directory.CreateDirectory(_root);
        _repository.GetServerSettingsAsync().Returns(new ServerSetting { TranscoderTempDirectory = _root });
        _repository.GetTunerProfileByPlaylistIdAsync(Arg.Any<Guid>()).Returns((IptvTunerProfile?)null);
    }

    public async ValueTask DisposeAsync()
    {
        await _coordinator.DetachAsync(_profileId);
        await _serving.CancelAsync();
        _listener?.Stop();
        _serving.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task A_segment_the_provider_never_answers_is_skipped_and_the_session_keeps_writing()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var media = await LiveMediaAsync(cancellationToken);
        var channel = Serve(media);

        var url = await Manager().StartTimeshiftSessionAsync(channel.Id, Guid.NewGuid(), _profileId, Roku);
        var playlist = PlaylistOf(url);
        var longestQuiet = await LongestQuietUntilAsync(playlist, segments: 8, TimeSpan.FromSeconds(60), cancellationToken);

        _unansweredRequests.Should().BePositive("the session reached the segment the provider never answers");
        SegmentCount(playlist).Should().BeGreaterThanOrEqualTo(8, "the session carries on past it");
        longestQuiet.Should().BeLessThan(TimeSpan.FromSeconds(12), "a dead segment costs one read timeout, not the stream");
    }

    private async Task<string> LiveMediaAsync(CancellationToken cancellationToken)
    {
        var folder = Path.Combine(_root, "upstream");
        Directory.CreateDirectory(folder);
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=40",
            "-f", "lavfi", "-i", "sine=duration=40",
            "-c:v", "libx264", "-preset", "veryfast", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p",
            "-force_key_frames", $"expr:gte(t,n_forced*{SegmentSeconds})",
            "-c:a", "aac",
            "-f", "hls", "-hls_time", SegmentSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "-hls_playlist_type", "vod",
            "-hls_segment_filename", Path.Combine(folder, "v%02d.ts"), Path.Combine(folder, "vod.m3u8"));
        return folder;
    }

    private IptvChannel Serve(string media)
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptAsync(_listener, media, _serving.Token);

        var channel = new IptvChannel
        {
            ExternalChannelId = "stitched",
            Name = "Stitched Live",
            StreamUrl = $"http://127.0.0.1:{port}/live.m3u8",
            PlaylistId = Guid.NewGuid(),
            VideoCodec = "h264",
            VideoProfile = "High",
            VideoLevel = 41,
            VideoHeight = 360,
            VideoFrameRate = 25,
            VideoInterlaced = false,
        };
        _repository.GetChannelWithPlaylistAsync(channel.Id).Returns(channel);
        return channel;
    }

    private async Task AcceptAsync(TcpListener listener, string media, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
            _ = AnswerAsync(client, media, cancellationToken);
        }
    }

    private async Task AnswerAsync(TcpClient client, string media, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                var network = client.GetStream();
                var path = await RequestPathAsync(network, cancellationToken);
                if (path is null) return;

                if (path == "/live.m3u8")
                {
                    await WriteAsync(network, "application/vnd.apple.mpegurl", Encoding.ASCII.GetBytes(LivePlaylist(media)), cancellationToken);
                }
                else if (path == "/" + UnansweredSegment)
                {
                    Interlocked.Increment(ref _unansweredRequests);
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                else
                {
                    var file = Path.Combine(media, Path.GetFileName(path));
                    if (File.Exists(file)) await WriteAsync(network, "video/mp2t", await File.ReadAllBytesAsync(file, cancellationToken), cancellationToken);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
            }
        }
    }

    private string LivePlaylist(string media)
    {
        _liveSince ??= DateTime.UtcNow;
        var total = Directory.GetFiles(media, "v*.ts").Length;
        var available = Math.Min(total, 3 + (int)((DateTime.UtcNow - _liveSince.Value).TotalSeconds / SegmentSeconds));
        var first = Math.Max(0, available - 6);
        var playlist = new StringBuilder($"#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:{SegmentSeconds}\n#EXT-X-MEDIA-SEQUENCE:{first}\n");
        for (var index = first; index < available; index++)
        {
            playlist.Append($"#EXTINF:{SegmentSeconds}.000000,\nv{index:00}.ts\n");
        }
        return playlist.ToString();
    }

    private static async Task<string?> RequestPathAsync(NetworkStream network, CancellationToken cancellationToken)
    {
        var request = new byte[8192];
        var received = 0;
        while (received < request.Length)
        {
            var read = await network.ReadAsync(request.AsMemory(received), cancellationToken);
            if (read == 0) return null;
            received += read;
            var text = Encoding.ASCII.GetString(request, 0, received);
            if (text.Contains("\r\n\r\n", StringComparison.Ordinal)) return text.Split(' ')[1].Split('?')[0];
        }
        return null;
    }

    private static async Task WriteAsync(NetworkStream network, string contentType, byte[] body, CancellationToken cancellationToken)
    {
        var head = $"HTTP/1.1 200 OK\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await network.WriteAsync(Encoding.ASCII.GetBytes(head), cancellationToken);
        await network.WriteAsync(body, cancellationToken);
    }

    private string PlaylistOf(string? url)
    {
        url.Should().NotBeNull();
        var parts = (url ?? string.Empty).Split('/');
        return Path.Combine(_root, TimeshiftCoordinator.TimeshiftSubdirectory, parts[^3], parts[^2], "index.m3u8");
    }

    private static int SegmentCount(string playlist) =>
        File.Exists(playlist) ? File.ReadAllLines(playlist).Count(line => line.StartsWith("#EXTINF", StringComparison.Ordinal)) : 0;

    private static async Task<TimeSpan> LongestQuietUntilAsync(string playlist, int segments, TimeSpan limit, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var count = SegmentCount(playlist);
        var lastChange = watch.Elapsed;
        var longest = TimeSpan.Zero;
        while (count < segments && watch.Elapsed < limit)
        {
            await Task.Delay(250, cancellationToken);
            var now = SegmentCount(playlist);
            if (now == count) continue;

            if (watch.Elapsed - lastChange > longest) longest = watch.Elapsed - lastChange;
            count = now;
            lastChange = watch.Elapsed;
        }
        return count < segments ? limit : longest;
    }

    private IptvManager Manager()
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { UseHardwareAcceleration = false });
        var slots = new EncodeSlots([_coordinator]);
        var signer = Substitute.For<IStreamingTokenSigner>();
        signer.Sign(default!, default!, default).ReturnsForAnyArgs("token");
        var users = Substitute.For<IUserManager>();
        users.GetUserAccountAsync(Arg.Any<Guid>()).Returns(new UserVM
        {
            HasAllIptvAccess = true,
            Profiles = new List<UserProfileVM> { new() { Id = _profileId, HasAllIptvAccess = true } }
        });
        var protector = Substitute.For<IIptvSecretProtector>();

        return new IptvManager(
            _repository,
            Substitute.For<IIptvEpgService>(),
            users,
            Substitute.For<ITaskQueueManager>(),
            _coordinator,
            _tuners,
            signer,
            new TimeshiftVideo(settings, Substitute.For<IHardwareCapabilityService>(), slots, NullLogger<TimeshiftVideo>.Instance),
            slots,
            Substitute.For<IIptvChannelLoader>(),
            new IptvUpstreamResolver(protector),
            new LiveInputResolver(new PlainHttp(), NullLogger<LiveInputResolver>.Instance),
            protector,
            NullLogger<IptvManager>.Instance);
    }
}
