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

        var playlist = Path.Combine(Path.GetDirectoryName(made[0]) ?? _root, AudiobookStreaming.PlaylistName);
        await File.WriteAllTextAsync(playlist, AudiobookStreaming.Playlist(length), TestContext.Current.CancellationToken);
        var joined = Path.Combine(_root, "joined.wav");
        Run("ffmpeg", "-v", "error", "-i", playlist, "-ac", "1", joined);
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

        var folder = string.Empty;
        foreach (var index in Enumerable.Range(16, 8).Concat(Enumerable.Range(0, 16)))
        {
            var made = await _segments.GetAsync(Guid.Empty, files, output, index, _root, TestContext.Current.CancellationToken);
            folder = Path.GetDirectoryName(made) ?? string.Empty;
        }
        var playlist = Path.Combine(folder, AudiobookStreaming.PlaylistName);
        await File.WriteAllTextAsync(playlist, AudiobookStreaming.Playlist(60), TestContext.Current.CancellationToken);
        var joined = Path.Combine(_root, "fast.wav");
        Run("ffmpeg", "-v", "error", "-i", playlist, "-ac", "1", joined);

        (new FileInfo(joined).Length / 2.0 / 48000).Should().BeApproximately(60, 0.3);
        PitchAt(joined, 27).Should().BeApproximately(300, 15);
        PitchAt(joined, 32).Should().BeApproximately(700, 15);
    }

    private static double Start(string path) =>
        double.Parse(Run("ffprobe", "-v", "error", "-show_entries", "stream=start_time", "-of", "csv=p=0", path).Split('\n')[0], CultureInfo.InvariantCulture);

    private static double PitchAt(string wav, int second)
    {
        var bytes = new byte[96000];
        using var file = File.OpenRead(wav);
        file.Seek(78 + second * 96000L, SeekOrigin.Begin);
        file.ReadExactly(bytes);
        var crossings = 0;
        for (var i = 2; i < bytes.Length; i += 2)
        {
            if (BitConverter.ToInt16(bytes, i - 2) < 0 && BitConverter.ToInt16(bytes, i) >= 0) crossings++;
        }
        return crossings;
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
