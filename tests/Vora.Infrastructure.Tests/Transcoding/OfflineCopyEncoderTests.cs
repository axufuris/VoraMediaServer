using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Downloads.Copies;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class OfflineCopyEncoderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-copy-").FullName;
    private readonly IEncodeSource _viewers = Substitute.For<IEncodeSource>();
    private readonly IEncodeSlots _slots = Substitute.For<IEncodeSlots>();
    private readonly IHardwareCapabilityService _hardware = Substitute.For<IHardwareCapabilityService>();
    private readonly OfflineCopyProgress _progress = new();
    private readonly List<FakeRun> _runs = [];

    public OfflineCopyEncoderTests()
    {
        _viewers.RunningEncodes(default).ReturnsForAnyArgs([]);
        _slots.HoldAsync(Token).ReturnsForAnyArgs(Substitute.For<IDisposable>());
        _slots.Assign(default, default, default, default).ReturnsForAnyArgs(new EncodeSlot(false, null));
        _hardware.ResolveAsync(default, default!, Token).ReturnsForAnyArgs((HardwareAccelerator?)null);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string Output => Path.Combine(_folder, "copy.part");

    private MediaPart Part(string? path = null, double seconds = 100) => new()
    {
        FilePath = path ?? Path.Combine(_folder, "film.mkv"),
        Duration = TimeSpan.FromSeconds(seconds),
        FileSizeBytes = 1_000_000_000,
        VideoTracks = [new MediaVideoTrack { StreamIndex = 0, Codec = "h264", Width = 1920, Height = 1080 }],
        AudioTracks = [new MediaAudioTrack { StreamIndex = 1, Codec = "aac", Language = "eng", IsDefault = true }, new MediaAudioTrack { StreamIndex = 2, Codec = "aac", Language = "fre" }]
    };

    private OfflineCopyEncoder Encoder(bool canPause, params Action<FakeRun>[] scripts) => new([_viewers], _slots, _hardware, _progress, NullLogger<OfflineCopyEncoder>.Instance)
    {
        Tick = TimeSpan.FromMilliseconds(20),
        Host = () => new TranscodeHost(canPause, false),
        Run = (_, arguments) =>
        {
            var run = new FakeRun(arguments, scripts[_runs.Count]);
            _runs.Add(run);
            return run;
        }
    };

    private Task<OfflineCopyOutcome> EncodeAsync(OfflineCopyEncoder encoder) => encoder.EncodeAsync(Guid.NewGuid(), Part(), OfflineQuality.P720, Output, new ServerSetting(), Token);

    private void Finish(FakeRun run, double seconds, int code = 0)
    {
        File.WriteAllText(Output, "x");
        run.Callbacks?.Progress(new TranscodeProgressReading(50, 2, seconds));
        run.Callbacks?.Exited(new TranscodeExit(code, () => false, () => "said"));
    }

    [Theory]
    [InlineData(100, 0, OfflineCopyOutcome.Made)]
    [InlineData(40, 0, OfflineCopyOutcome.Failed)]
    [InlineData(100, 1, OfflineCopyOutcome.Failed)]
    public async Task A_copy_counts_only_when_it_reached_the_end(double reached, int code, OfflineCopyOutcome outcome) =>
        (await EncodeAsync(Encoder(true, run => Finish(run, reached, code)))).Should().Be(outcome);

    [Fact]
    public async Task It_pauses_while_somebody_watches_something_converted_and_then_goes_on()
    {
        var encoder = Encoder(true, _ => { });
        var work = EncodeAsync(encoder);

        _viewers.RunningEncodes(default).ReturnsForAnyArgs([default!]);
        await WaitAsync(() => _runs[0].Pauses.Count == 1);
        _viewers.RunningEncodes(default).ReturnsForAnyArgs([]);
        await WaitAsync(() => _runs[0].Pauses.Count == 2);
        Finish(_runs[0], 100);

        (await work).Should().Be(OfflineCopyOutcome.Made);
        _runs[0].Pauses.Should().Equal(true, false);
    }

    [Fact]
    public async Task It_gives_way_where_ffmpeg_cannot_pause()
    {
        _viewers.RunningEncodes(default).ReturnsForAnyArgs([default!]);

        (await EncodeAsync(Encoder(false, _ => { }))).Should().Be(OfflineCopyOutcome.GaveWay);
        _runs[0].IsStopped.Should().BeTrue();
    }

    [Fact]
    public async Task A_graphics_card_that_fails_leaves_it_to_the_processor()
    {
        _hardware.ResolveAsync(default, default!, Token).ReturnsForAnyArgs(new HardwareAccelerator(HardwareAccelerationType.Nvidia, "0", GpuVendor.Nvidia));
        _slots.Assign(default, default, default, default).ReturnsForAnyArgs(new EncodeSlot(true, null));

        (await EncodeAsync(Encoder(true, run => Finish(run, 1, 1), run => Finish(run, 100)))).Should().Be(OfflineCopyOutcome.Made);

        _runs[0].Arguments.Should().Contain("h264_nvenc");
        _runs[1].Arguments.Should().Contain("libx264");
    }

    [Theory]
    [InlineData(OfflineQuality.P720, 90, "scale=720:1280")]
    [InlineData(OfflineQuality.P1080, 90, "scale=1080:1920")]
    [InlineData(OfflineQuality.P1080, 0, "scale=1920:1080")]
    public async Task An_hdr_phone_video_keeps_its_full_size_either_way_up(OfflineQuality quality, int rotation, string scale)
    {
        var part = Part();
        part.VideoTracks = [new MediaVideoTrack { StreamIndex = 0, Codec = "hevc", Width = 3840, Height = 2160, HdrType = "HLG", Rotation = rotation }];

        await Encoder(true, run => Finish(run, 100)).EncodeAsync(Guid.NewGuid(), part, quality, Output, new ServerSetting(), Token);

        string.Join(' ', _runs[0].Arguments).Should().Contain(scale);
    }

    [Fact]
    public async Task A_server_that_stops_ends_ffmpeg()
    {
        using var stop = new CancellationTokenSource();
        var work = Encoder(true, _ => { }).EncodeAsync(Guid.NewGuid(), Part(), OfflineQuality.P720, Output, new ServerSetting(), stop.Token);

        await stop.CancelAsync();

        await FluentActions.Awaiting(() => work).Should().ThrowAsync<OperationCanceledException>();
        _runs[0].IsStopped.Should().BeTrue();
    }

    [Fact]
    public async Task A_real_copy_is_720p_h264_with_both_languages_in_stereo()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var source = Path.Combine(_folder, "film.mkv");
        await FfmpegTool.RunAsync(Token, "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=24:duration=6", "-f", "lavfi", "-i", "sine=440:duration=6", "-f", "lavfi", "-i", "sine=880:duration=6",
            "-map", "0", "-map", "1", "-map", "2", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "ac3", "-ac", "6", source);
        var encoder = new OfflineCopyEncoder([_viewers], _slots, _hardware, _progress, NullLogger<OfflineCopyEncoder>.Instance);

        (await encoder.EncodeAsync(Guid.NewGuid(), Part(source, 6), OfflineQuality.P720, Output, new ServerSetting(), Token)).Should().Be(OfflineCopyOutcome.Made);

        using var probed = JsonDocument.Parse(await ProbeAsync(Output));
        var streams = probed.RootElement.GetProperty("streams").EnumerateArray().ToList();
        streams.Select(s => s.GetProperty("codec_name").GetString()).Should().Equal("h264", "aac", "aac");
        streams[0].GetProperty("height").GetInt32().Should().Be(720);
        streams[0].GetProperty("pix_fmt").GetString().Should().Be("yuv420p");
        streams.Skip(1).Select(s => s.GetProperty("channels").GetInt32()).Should().Equal(2, 2);
        streams.Skip(1).Select(s => s.GetProperty("tags").GetProperty("language").GetString()?.Replace("fra", "fre")).Should().Equal("eng", "fre");
        double.Parse(probed.RootElement.GetProperty("format").GetProperty("duration").GetString() ?? "0", System.Globalization.CultureInfo.InvariantCulture).Should().BeApproximately(6, 0.2);
        var head = (await File.ReadAllBytesAsync(Output, Token)).AsSpan();
        head.IndexOf("moov"u8).Should().BeLessThan(head.IndexOf("mdat"u8));
    }

    [Fact]
    public async Task A_real_copy_pauses_and_goes_on()
    {
        Assert.SkipUnless(FfmpegTool.IsJellyfinBuild(), FfmpegTool.JellyfinSkipReason);
        var source = Path.Combine(_folder, "film.mkv");
        await FfmpegTool.RunAsync(Token, "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=24:duration=60", "-c:v", "libx264", "-preset", "ultrafast", source);
        var part = Part(source, 60);
        part.AudioTracks.Clear();
        var id = Guid.NewGuid();
        var encoder = new OfflineCopyEncoder([_viewers], _slots, _hardware, _progress, NullLogger<OfflineCopyEncoder>.Instance) { Tick = TimeSpan.FromMilliseconds(100) };
        var work = encoder.EncodeAsync(id, part, OfflineQuality.P1080, Output, new ServerSetting(), Token);

        await WaitAsync(() => _progress.Of(id) > 0);
        _viewers.RunningEncodes(default).ReturnsForAnyArgs([default!]);
        await Task.Delay(2000, Token);
        var held = _progress.Of(id);
        await Task.Delay(3000, Token);
        _progress.Of(id).Should().Be(held).And.BeLessThan(1);
        _viewers.RunningEncodes(default).ReturnsForAnyArgs([]);

        (await work).Should().Be(OfflineCopyOutcome.Made);
    }

    private static async Task<string> ProbeAsync(string file)
    {
        var start = new System.Diagnostics.ProcessStartInfo("ffprobe") { RedirectStandardOutput = true };
        foreach (var argument in new[] { "-v", "error", "-show_streams", "-show_format", "-of", "json", file }) start.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("ffprobe did not start");
        return await process.StandardOutput.ReadToEndAsync(Token);
    }

    private static async Task WaitAsync(Func<bool> until)
    {
        for (var tries = 0; tries < 1500 && !until(); tries++) await Task.Delay(20, Token);
        until().Should().BeTrue();
    }

    private sealed class FakeRun(IReadOnlyList<string> arguments, Action<FakeRun> script) : ITranscodeRun
    {
        public IReadOnlyList<string> Arguments => arguments;
        public bool HasExited => false;
        public TranscodeExit? Exit => null;
        public TranscodeCallbacks? Callbacks { get; private set; }
        public List<bool> Pauses { get; } = [];
        public bool IsStopped { get; private set; }

        public void Start(TranscodeCallbacks callbacks)
        {
            Callbacks = callbacks;
            script(this);
        }

        public Task<bool> SetPausedAsync(bool paused)
        {
            Pauses.Add(paused);
            return Task.FromResult(true);
        }

        public void Stop() => IsStopped = true;

        public void Dispose()
        {
        }
    }
}
