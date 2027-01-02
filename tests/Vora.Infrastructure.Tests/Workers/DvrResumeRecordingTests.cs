using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Iptv;
using Vora.Application.Notifications;
using Vora.Application.Settings;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Tests.Transcoding;
using Vora.Infrastructure.Workers;

namespace Vora.Infrastructure.Tests.Workers;

public sealed class DvrResumeRecordingTests : IDisposable
{
    private const int FirstPartBytes = 6_000_123;

    private readonly string _root = Directory.CreateTempSubdirectory("vora-dvr-resume-").FullName;
    private readonly IIptvRepository _repo = Substitute.For<IIptvRepository>();
    private readonly TunerRegistry _tuners = new();
    private readonly CancellationTokenSource _serving = new();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public void Dispose()
    {
        _serving.Cancel();
        _listener.Stop();
        _serving.Dispose();
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    [Fact]
    public async Task The_rest_of_a_programme_is_added_to_what_was_recorded_before_the_restart_and_converts()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var sample = await SampleAsync(cancellationToken);
        var session = Interrupted(sample);
        var service = Service(Serve(sample, chunkDelay: TimeSpan.FromMilliseconds(60)));

        await service.ResumeRecordingAsync(session.Id);
        session.ErrorMessage.Should().Be(DvrRecordingService.CutShortReason);
        _tuners.ActiveCount(session.Schedule.Channel.PlaylistId).Should().Be(1);
        await WaitUntilAsync(() => Length(session) > FirstPartBytes + 4_000_000, cancellationToken);
        await service.StopRecordingAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Completed);
        _tuners.ActiveCount(session.Schedule.Channel.PlaylistId).Should().Be(0);

        foreach (var remuxOnly in new[] { true, false })
        {
            var converted = Path.Combine(_root, $"converted-{remuxOnly}.mp4");
            var settings = new ServerSetting { BackgroundX264Preset = 0, DisableVideoTranscoding = remuxOnly };
            await FfmpegTool.RunAsync(cancellationToken, [.. DvrPostProcessingWorker.BuildFfmpegArgs(session.OutputFilePath ?? string.Empty, converted, settings, encoder: null)]);

            var expectedSeconds = Length(session) / (double)new FileInfo(sample).Length * SampleSeconds;
            (await DecodedSecondsAsync(converted, cancellationToken)).Should().BeApproximately(expectedSeconds, 2.5);
        }
    }

    [Fact]
    public async Task A_channel_that_keeps_ending_after_the_restart_does_not_delete_the_first_part()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var sample = await SampleAsync(cancellationToken);
        var session = Interrupted(sample);
        var service = Service(Serve(sample, chunkDelay: TimeSpan.Zero, sentBytes: 1_000_000));

        await service.ResumeRecordingAsync(session.Id);
        await WaitUntilAsync(() => session.Status != IptvRecordingSessionStatus.Recording, cancellationToken);

        session.Status.Should().Be(IptvRecordingSessionStatus.Completed);
        Length(session).Should().BeGreaterThanOrEqualTo(FirstPartBytes);
    }

    [Fact]
    public async Task A_channel_that_comes_back_later_than_the_server_is_waited_for()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var sample = await SampleAsync(cancellationToken);
        var session = Interrupted(sample);
        var service = Service(Serve(sample, chunkDelay: TimeSpan.FromMilliseconds(60), refusedFor: TimeSpan.FromSeconds(15)));

        await service.ResumeRecordingAsync(session.Id);
        await WaitUntilAsync(() => Length(session) > FirstPartBytes + 1_000_000, cancellationToken);
        await service.StopRecordingAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Completed);
    }

    private const int SampleSeconds = 30;

    private async Task<string> SampleAsync(CancellationToken cancellationToken)
    {
        var path = Path.Combine(_root, "sample.ts");
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", $"testsrc2=size=640x360:rate=30:duration={SampleSeconds}",
            "-f", "lavfi", "-i", $"sine=duration={SampleSeconds}",
            "-c:v", "libx264", "-preset", "ultrafast", "-g", "30", "-b:v", "4M", "-minrate", "4M", "-maxrate", "4M", "-bufsize", "1M", "-nal-hrd", "cbr",
            "-c:a", "aac", "-f", "mpegts", path);
        return path;
    }

    private IptvRecordingSession Interrupted(string sample)
    {
        var session = new IptvRecordingSession
        {
            Id = Guid.NewGuid(),
            Title = "The Long Game",
            Status = IptvRecordingSessionStatus.Recording,
            EndTime = DateTime.UtcNow.AddHours(1),
            OutputFilePath = Path.Combine(_root, "recording.ts"),
            Schedule = new IptvRecordingSchedule { Channel = new IptvChannel { ExternalChannelId = "news", Name = "News", StreamUrl = "http://127.0.0.1/", PlaylistId = Guid.NewGuid() } }
        };
        File.WriteAllBytes(session.OutputFilePath, File.ReadAllBytes(sample)[..FirstPartBytes]);

        _repo.GetSessionByIdAsync(session.Id).Returns(session);
        _repo.When(r => r.UpdateSessionStatusAsync(session.Id, Arg.Any<IptvRecordingSessionStatus>(), Arg.Any<string?>(), Arg.Any<string?>()))
            .Do(call =>
            {
                session.ErrorMessage = call.ArgAt<string?>(3) ?? session.ErrorMessage;
                session.Status = call.Arg<IptvRecordingSessionStatus>();
            });
        return session;
    }

    private DvrRecordingService Service(string url)
    {
        var upstream = new IptvUpstream(url, IptvRequestPolicy.None);
        var upstreams = Substitute.For<IIptvUpstreamResolver>();
        upstreams.Resolve(Arg.Any<IptvPlaylist?>(), Arg.Any<IptvChannel>()).Returns(upstream);
        var inputs = Substitute.For<ILiveInputResolver>();
        inputs.ResolveAsync(Arg.Any<IptvUpstream>(), Arg.Any<CancellationToken>()).Returns(new LiveInput(url));
        var services = new ServiceCollection()
            .AddSingleton(_repo)
            .AddSingleton(upstreams)
            .AddSingleton(Substitute.For<IDvrManager>())
            .AddSingleton(Substitute.For<IClientNotifier>())
            .AddSingleton(Substitute.For<IAdminNotificationManager>())
            .AddSingleton(Substitute.For<ISystemSettingsRepository>())
            .BuildServiceProvider();
        return new DvrRecordingService(services, _tuners, inputs, Options.Create(new StoragePathsOptions()), NullLogger<DvrRecordingService>.Instance);
    }

    private static long Length(IptvRecordingSession session) => new FileInfo(session.OutputFilePath ?? string.Empty).Length;

    private static async Task WaitUntilAsync(Func<bool> done, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(90));
        while (!done()) await Task.Delay(100, limit.Token);
    }

    private static async Task<double> DecodedSecondsAsync(string video, CancellationToken cancellationToken)
    {
        var hashes = Encoding.UTF8.GetString(await FfmpegTool.RunAsync(cancellationToken, "-i", video, "-map", "0:v:0", "-fps_mode", "passthrough", "-f", "framemd5", "-"));
        var times = hashes.Split('\n').Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => long.Parse(line.Split(',')[2], CultureInfo.InvariantCulture)).ToList();
        var timeBase = hashes.Split('\n').First(line => line.StartsWith("#tb 0:", StringComparison.Ordinal)).Split(':')[1].Trim().Split('/');
        return (times[^1] - times[0]) * double.Parse(timeBase[0], CultureInfo.InvariantCulture) / double.Parse(timeBase[1], CultureInfo.InvariantCulture);
    }

    private string Serve(string sample, TimeSpan chunkDelay, int? sentBytes = null, TimeSpan refusedFor = default)
    {
        _listener.Start();
        var stream = File.ReadAllBytes(sample);
        _ = AcceptAsync(stream[..(sentBytes ?? stream.Length)], chunkDelay, DateTime.UtcNow + refusedFor, _serving.Token);
        return $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/live.ts";
    }

    private async Task AcceptAsync(byte[] stream, TimeSpan chunkDelay, DateTime opensAt, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                using var client = await _listener.AcceptTcpClientAsync(cancellationToken);
                if (DateTime.UtcNow < opensAt) continue;
                try
                {
                    await SendAsync(client.GetStream(), stream, chunkDelay, cancellationToken);
                }
                catch (IOException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }
    }

    private static async Task SendAsync(NetworkStream network, byte[] stream, TimeSpan chunkDelay, CancellationToken cancellationToken)
    {
        await network.ReadAsync(new byte[8192], cancellationToken);
        await network.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nContent-Length: {stream.Length}\r\nConnection: close\r\n\r\n"), cancellationToken);
        for (var offset = 0; offset < stream.Length; offset += 65536)
        {
            await network.WriteAsync(stream.AsMemory(offset, Math.Min(65536, stream.Length - offset)), cancellationToken);
            await Task.Delay(chunkDelay, cancellationToken);
        }
    }
}
