using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Application.Books;
using Vora.Application.Maintenance;
using Vora.Plugins;
using Vora.Transcoding;

namespace Vora.Infrastructure.Books;

public sealed class FFmpegAudiobookSegments(ILogger<FFmpegAudiobookSegments> logger) : IAudiobookSegments, IDisposable
{
    public static readonly TimeSpan StopsAfter = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(6);

    // FFmpeg makes about eight seconds of audio a second once it is under way, so
    // waiting for it to come this far takes two seconds. Starting again is quicker
    // than waiting for anything further on.
    private const int ReachableAhead = 6;
    private const double LeadIn = 1;
    private const string FolderPrefix = "book_";

    private static readonly TimeSpan SlowestSegment = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LookAgainAfter = TimeSpan.FromMilliseconds(100);

    private sealed class Run(Process process, int first, DateTime startedAt)
    {
        public Process Process { get; } = process;
        public int First { get; } = first;
        public DateTime StartedAt { get; } = startedAt;
        public int Latest { get; set; } = first - 1;
        public DateTime AskedAt { get; set; } = DateTime.UtcNow;
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Run> _runs = new(StringComparer.Ordinal);

    public async Task<string?> GetAsync(Guid bookId, IReadOnlyList<BookFile> files, AudiobookOutput output, int index, string transcodeFolder, CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(transcodeFolder, AppStorageFolders.AudioCacheFolderName, FolderPrefix + Fingerprint(bookId, files, output));
        var wanted = Path.Combine(folder, $"{index}.ts");
        var deadline = DateTime.UtcNow + SlowestSegment;
        var starts = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_lock)
            {
                _runs.TryGetValue(folder, out var run);
                if (run != null) run.AskedAt = DateTime.UtcNow;
                if (File.Exists(wanted)) return wanted;

                if (run == null || run.Process.HasExited || !Reaches(run, folder, index))
                {
                    if (++starts > 2)
                    {
                        logger.LogWarning("FFmpeg made no audio for part {Index} of audiobook {BookId}.", index, bookId);
                        return null;
                    }
                    Stop(folder);
                    if (Start(folder, files, output, index) is not { } started) return null;
                    _runs[folder] = started;
                }
            }

            if (DateTime.UtcNow > deadline)
            {
                logger.LogWarning("Gave up waiting for part {Index} of audiobook {BookId}.", index, bookId);
                return null;
            }
            await Task.Delay(LookAgainAfter, cancellationToken);
        }
    }

    public static List<string> Arguments(string folder, string listPath, double skipSeconds, AudiobookOutput output, int index) =>
    [
        "-hide_banner", "-nostdin", "-loglevel", "error", "-y",
        "-readrate", "8", "-readrate_initial_burst", "180",
        "-copyts", "-f", "concat", "-safe", "0", "-i", listPath,
        "-map", "0:a:0", "-vn", "-sn", "-dn", "-map_metadata", "-1", "-map_chapters", "-1",
        "-c:a", "aac", "-b:a", $"{output.Kbps}k", "-ac", "2", "-ar", "48000", "-af", CutTo(skipSeconds) + (output.Speed == 1 ? string.Empty : $",atempo={Seconds(output.Speed)}"),
        "-output_ts_offset", Seconds(index * AudiobookStreaming.SegmentSeconds),
        "-muxdelay", "0", "-muxpreload", "0",
        "-f", "hls", "-hls_time", Seconds(AudiobookStreaming.SegmentSeconds), "-hls_list_size", "0",
        "-hls_segment_type", "mpegts", "-hls_flags", "temp_file", "-start_number", index.ToString(CultureInfo.InvariantCulture),
        "-hls_segment_filename", MuxerPath.For(Path.Combine(folder, "%d.ts")),
        MuxerPath.For(Path.Combine(folder, "run.m3u8"))
    ];

    /// <summary>
    /// The files from a place on. FFmpeg's concat reader can't seek: with <c>-ss</c> it reads everything before the place, a minute for ten hours.
    /// The list opens the first file just before the place instead, and <see cref="CutTo"/> drops what is left to skip.
    /// </summary>
    public static (string List, double SkipSeconds) ConcatFrom(IReadOnlyList<BookFile> files, double startSeconds)
    {
        var skip = startSeconds;
        var first = 0;
        while (first < files.Count - 1 && skip >= files[first].DurationSeconds) skip -= files[first++].DurationSeconds;

        var opensAt = Math.Max(0, skip - LeadIn);
        var list = new StringBuilder("ffconcat version 1.0\n");
        foreach (var (file, i) in files.Skip(first).Select((file, i) => (file, i)))
        {
            var from = i == 0 ? opensAt : 0;
            list.Append("file '").Append(LinkedFiles.FinalPath(file.Path).Replace('\\', Path.DirectorySeparatorChar == '\\' ? '/' : '\\').Replace("'", "'\\''")).Append("'\n");
            list.Append("duration ").Append(Seconds(Math.Max(0, file.DurationSeconds - from))).Append('\n');
            if (from > 0) list.Append("inpoint ").Append(Seconds(from)).Append('\n');
        }
        return (list.ToString(), skip - opensAt);
    }

    /// <summary>Drops the sound before the place by its own timestamps, which needs <c>-copyts</c>: some formats can only be opened half a second early.</summary>
    public static string CutTo(double skipSeconds) => $"atrim=start={Seconds(skipSeconds)},asetpts=PTS-STARTPTS";

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var folder in _runs.Keys.ToList()) Stop(folder);
        }
    }

    private static bool Reaches(Run run, string folder, int index)
    {
        if (index < run.First) return false;
        while (IsMadeBy(run, Path.Combine(folder, $"{run.Latest + 1}.ts"))) run.Latest++;
        return index <= run.Latest + ReachableAhead;
    }

    // Parts left by an earlier run say nothing about how far this one has come.
    private static bool IsMadeBy(Run run, string part) => File.Exists(part) && File.GetLastWriteTimeUtc(part) >= run.StartedAt;

    private Run? Start(string folder, IReadOnlyList<BookFile> files, AudiobookOutput output, int index)
    {
        try
        {
            SweepOldFolders(Path.GetDirectoryName(folder), folder);
            Directory.CreateDirectory(folder);
            var (list, skip) = ConcatFrom(files, index * AudiobookStreaming.SegmentSeconds * output.Speed);
            var listPath = Path.Combine(folder, "files.txt");
            File.WriteAllText(listPath, list);

            var info = new ProcessStartInfo { FileName = ToolPaths.Ffmpeg, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in Arguments(folder, listPath, skip, output, index)) info.ArgumentList.Add(argument);

            if (Process.Start(info) is not { } process) return null;
            var run = new Run(process, index, File.GetLastWriteTimeUtc(listPath));
            _ = WatchAsync(folder, run);
            return run;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            logger.LogError(ex, "Could not start FFmpeg for an audiobook.");
            return null;
        }
    }

    private async Task WatchAsync(string folder, Run run)
    {
        var errors = run.Process.StandardError.ReadToEndAsync();
        var exited = run.Process.WaitForExitAsync();
        while (await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(10))) != exited)
        {
            lock (_lock)
            {
                if (DateTime.UtcNow - run.AskedAt < StopsAfter) continue;
                if (_runs.TryGetValue(folder, out var current) && ReferenceEquals(current, run)) Stop(folder);
            }
        }

        var text = (await errors).Trim();
        if (text.Length > 0) logger.LogWarning("FFmpeg said while converting an audiobook: {Errors}", text);
    }

    private void Stop(string folder)
    {
        if (!_runs.Remove(folder, out var run)) return;
        try
        {
            if (!run.Process.HasExited)
            {
                run.Process.Kill(entireProcessTree: true);
                run.Process.WaitForExit(TimeSpan.FromSeconds(5));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            logger.LogDebug(ex, "FFmpeg had already ended.");
        }
    }

    private void SweepOldFolders(string? parent, string keep)
    {
        if (parent == null || !Directory.Exists(parent)) return;
        foreach (var old in Directory.EnumerateDirectories(parent, FolderPrefix + "*"))
        {
            if (string.Equals(old, keep, StringComparison.Ordinal) || _runs.ContainsKey(old) || Directory.GetLastWriteTimeUtc(old) > DateTime.UtcNow - KeptFor) continue;
            try
            {
                Directory.Delete(old, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogDebug(ex, "Could not remove {Folder} yet.", old);
            }
        }
    }

    private static string Fingerprint(Guid bookId, IReadOnlyList<BookFile> files, AudiobookOutput output)
    {
        var seed = string.Join('\n', files.Select(f => $"{f.Path}|{LinkedFiles.SizeOnDisk(f.Path)}|{f.DurationSeconds.ToString(CultureInfo.InvariantCulture)}"));
        return $"{bookId:N}_{output.Kbps}_{(int)Math.Round(output.Speed * 100)}_{(int)Math.Round(AudiobookStreaming.SegmentSeconds * 1000)}_{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed)))[..16].ToLowerInvariant()}";
    }

    private static string Seconds(double seconds) => seconds.ToString("0.######", CultureInfo.InvariantCulture);
}
