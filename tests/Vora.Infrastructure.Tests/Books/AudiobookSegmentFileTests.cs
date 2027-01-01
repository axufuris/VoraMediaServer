using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Books;
using Vora.Infrastructure.Books;
using Vora.Infrastructure.Tests.Transcoding;

namespace Vora.Infrastructure.Tests.Books;

public sealed class AudiobookSegmentFileTests : IDisposable
{
    private const string SkipReason = "Needs ffmpeg and ffprobe on PATH.";

    private readonly string _root = Directory.CreateTempSubdirectory("vora-book-segments-").FullName;
    private readonly FFmpegAudiobookSegments _segments = new(NullLogger<FFmpegAudiobookSegments>.Instance);

    public static bool HasTools => FfmpegTool.IsAvailable();

    public void Dispose()
    {
        _segments.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasTools))]
    public async Task Parts_made_by_different_runs_join_into_one_timeline()
    {
        var files = new List<BookFile>();
        foreach (var (name, seconds, pitch) in new[] { ("01 it's one.mp3", 37, 300), ("02 two.mp3", 300, 500), ("03 three.mp3", 125, 700) })
        {
            var path = Path.Combine(_root, name);
            Run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", $"sine=frequency={pitch}:sample_rate=44100:duration={seconds}", "-c:a", "libmp3lame", "-b:a", "64k", path);
            files.Add(new BookFile(path, double.Parse(Run("ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", path), CultureInfo.InvariantCulture), "mp3"));
        }
        var length = files.Sum(f => f.DurationSeconds);
        var last = AudiobookStreaming.SegmentCount(length) - 1;
        var order = Enumerable.Range(0, 5).Concat(Enumerable.Range(160, last - 159)).Concat(Enumerable.Range(5, 155)).ToList();

        var made = new Dictionary<int, string>();
        foreach (var index in order)
        {
            made[index] = (await _segments.GetAsync(Guid.Empty, files, new AudiobookOutput(64, 1), index, _root, TestContext.Current.CancellationToken)).Should().NotBeNull().And.Subject ?? string.Empty;
        }

        foreach (var index in new[] { 0, 1, 4, 5, 159, 160, last - 1 })
        {
            var times = Run("ffprobe", "-v", "error", "-show_entries", "packet=pts_time", "-of", "csv=p=0", made[index])
                .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(t => double.Parse(t.Trim().Trim(','), CultureInfo.InvariantCulture)).ToList();
            times.Count.Should().BeInRange(119, 121, "part {0} holds {1} seconds", index, AudiobookStreaming.SegmentSeconds);
            (times[0] - index * AudiobookStreaming.SegmentSeconds).Should().BeApproximately(Start(made[0]), 0.05, "part {0} starts on the shared timeline", index);
        }

        var joined = await JoinAsync(made.Values, length);
        (new FileInfo(joined).Length / 2.0 / 48000).Should().BeApproximately(length, 0.3);
        foreach (var (at, pitch) in new[] { (20, 300), (50, 500), (328, 500), (343, 700), (409, 700), (450, 700) })
        {
            PitchAt(joined, at).Should().BeApproximately(pitch, 15, "the sound at {0}s comes from the right file", at);
        }
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasTools))]
    public async Task A_faster_stream_keeps_the_pitch_and_runs_through_the_book_sooner()
    {
        var path = Path.Combine(_root, "book.m4b");
        Run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "sine=frequency=300:duration=60", "-f", "lavfi", "-i", "sine=frequency=700:duration=60", "-filter_complex", "concat=n=2:v=0:a=1", "-c:a", "aac", "-f", "mp4", path);
        var files = new List<BookFile> { new(path, 120, "aac") };
        var output = new AudiobookOutput(64, 2);

        var made = new List<string>();
        foreach (var index in Enumerable.Range(16, 8).Concat(Enumerable.Range(0, 16)))
        {
            made.Add(await _segments.GetAsync(Guid.Empty, files, output, index, _root, TestContext.Current.CancellationToken) ?? string.Empty);
        }
        var joined = await JoinAsync(made, 60);

        (new FileInfo(joined).Length / 2.0 / 48000).Should().BeApproximately(60, 0.3);
        PitchAt(joined, 27).Should().BeApproximately(300, 15);
        PitchAt(joined, 32).Should().BeApproximately(700, 15);
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasTools))]
    public async Task A_jump_ahead_does_not_wait_for_the_audio_in_between()
    {
        var path = Path.Combine(_root, "long.mp3");
        Run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "sine=frequency=300:duration=900", "-c:a", "libmp3lame", "-b:a", "64k", path);
        var files = new List<BookFile> { new(path, 900, "mp3") };

        async Task<string> GetAsync(int index) =>
            await _segments.GetAsync(Guid.Empty, files, new AudiobookOutput(64, 1), index, _root, TestContext.Current.CancellationToken) ?? string.Empty;

        async Task<TimeSpan> TimeAsync(int index)
        {
            var clock = Stopwatch.StartNew();
            (await GetAsync(index)).Should().NotBeEmpty();
            return clock.Elapsed;
        }

        async Task UntilMadeAsync(string folder, int index)
        {
            while (!File.Exists(Path.Combine(folder, $"{index}.ts"))) await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        var folder = Path.GetDirectoryName(await GetAsync(0)) ?? string.Empty;
        await UntilMadeAsync(folder, 75);
        (await TimeAsync(115)).Should().BeLessThan(TimeSpan.FromSeconds(7), "FFmpeg would need over 12 seconds to come that far");

        folder = Path.GetDirectoryName(await GetAsync(200)) ?? string.Empty;
        await UntilMadeAsync(folder, 275);
        await GetAsync(190);
        (await TimeAsync(315)).Should().BeLessThan(TimeSpan.FromSeconds(7), "the parts an earlier run left are not how far this one has come");
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasTools))]
    public async Task People_at_different_places_of_one_book_all_get_their_part()
    {
        var path = Path.Combine(_root, "shared.mp3");
        Run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "sine=frequency=300:duration=1800", "-c:a", "libmp3lame", "-b:a", "64k", path);
        var files = new List<BookFile> { new(path, 1800, "mp3") };
        var places = new[] { 600, 20, 450, 0, 300, 150, 690 };

        for (var round = 0; round < 3; round++)
        {
            var step = round;
            var made = await Task.WhenAll(places.Select(place =>
                _segments.GetAsync(Guid.Empty, files, new AudiobookOutput(64, 1), place + step, _root, TestContext.Current.CancellationToken)));

            made.Should().NotContainNulls();
            made.Select(Path.GetFileName).Should().Equal(places.Select(place => $"{place + step}.ts"));
        }
    }

    [Theory(Skip = SkipReason, SkipUnless = nameof(HasTools))]
    [InlineData("book.m4b", "aac", "mp4")]
    [InlineData("book.mp3", "libmp3lame", "mp3")]
    [InlineData("book.opus", "libopus", "ogg")]
    public async Task A_place_late_in_a_long_file_opens_at_once(string name, string codec, string format)
    {
        const double turnsAt = 2300;
        var path = Path.Combine(_root, name);
        Run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", $"aevalsrc=0.5*sin(2*PI*t*if(lt(t\\,{turnsAt})\\,300\\,700)):sample_rate=16000:duration=2400", "-c:a", codec, "-b:a", "32k", "-f", format, path);
        var index = (int)(turnsAt / AudiobookStreaming.SegmentSeconds);

        var clock = Stopwatch.StartNew();
        var made = await _segments.GetAsync(Guid.Empty, [new BookFile(path, 2400, codec)], new AudiobookOutput(64, 1), index, _root, TestContext.Current.CancellationToken);
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3), "nothing before the place has to be read");

        var sound = Path.Combine(_root, "part.wav");
        Run("ffmpeg", "-v", "error", "-i", made ?? string.Empty, "-ac", "1", "-ar", "48000", sound);
        var turn = turnsAt - index * AudiobookStreaming.SegmentSeconds;
        PitchAt(sound, turn - 0.3, 0.2).Should().BeApproximately(300, 15);
        PitchAt(sound, turn + 0.1, 0.2).Should().BeApproximately(700, 15);
    }

    [Fact]
    public void The_list_opens_the_first_file_just_before_the_place()
    {
        List<BookFile> files = [new("a.mp3", 100, "mp3"), new("b.mp3", 200, "mp3"), new("c.mp3", 300, "mp3")];

        var (list, skip) = FFmpegAudiobookSegments.ConcatFrom(files, 150);

        skip.Should().Be(1);
        list.Should().NotContain("a.mp3").And.Contain("duration 151\ninpoint 49\n").And.EndWith("duration 300\n");
        FFmpegAudiobookSegments.ConcatFrom(files, 100.25).SkipSeconds.Should().Be(0.25);
        FFmpegAudiobookSegments.ConcatFrom(files, 0).List.Should().NotContain("inpoint");
    }

    private async Task<string> JoinAsync(IEnumerable<string> parts, double length)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "joined")).FullName;
        foreach (var part in parts) File.Copy(part, Path.Combine(folder, Path.GetFileName(part)));
        var playlist = Path.Combine(folder, AudiobookStreaming.PlaylistName);
        await File.WriteAllTextAsync(playlist, AudiobookStreaming.Playlist(length), TestContext.Current.CancellationToken);
        var joined = Path.Combine(folder, "joined.wav");
        Run("ffmpeg", "-v", "error", "-i", playlist, "-ac", "1", joined);
        return joined;
    }

    private static double Start(string path) =>
        double.Parse(Run("ffprobe", "-v", "error", "-show_entries", "stream=start_time", "-of", "csv=p=0", path).Split('\n')[0], CultureInfo.InvariantCulture);

    private static double PitchAt(string wav, double second, double length = 1)
    {
        var bytes = new byte[2 * (int)(48000 * length)];
        using var file = File.OpenRead(wav);
        file.Seek(78 + 2 * (long)(second * 48000), SeekOrigin.Begin);
        file.ReadExactly(bytes);
        var crossings = 0;
        for (var i = 2; i < bytes.Length; i += 2)
        {
            if (BitConverter.ToInt16(bytes, i - 2) < 0 && BitConverter.ToInt16(bytes, i) >= 0) crossings++;
        }
        return crossings / length;
    }

    private static string Run(string tool, params string[] arguments)
    {
        var start = new ProcessStartInfo(tool) { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException(tool);
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0);
        return output.Trim();
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(HasTools))]
    public async Task Chapters_length_and_codec_are_read_from_a_real_file()
    {
        var meta = Path.Combine(_root, "meta.txt");
        await File.WriteAllTextAsync(meta, ";FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=12000\ntitle=Opening\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=12000\nEND=30000\ntitle=Café\n", TestContext.Current.CancellationToken);
        var path = Path.Combine(_root, "book.m4b");
        Run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "sine=duration=30", "-i", meta, "-map_metadata", "1", "-c:a", "aac", "-f", "mp4", path);

        var facts = await new FFprobeAudiobookProbe(NullLogger<FFprobeAudiobookProbe>.Instance).ReadAsync(path, TestContext.Current.CancellationToken);

        facts?.DurationSeconds.Should().BeApproximately(30, 0.1);
        facts?.Codec.Should().Be("aac");
        facts?.Chapters.Select(c => c.Title).Should().Equal("Opening", "Café");
    }
}
