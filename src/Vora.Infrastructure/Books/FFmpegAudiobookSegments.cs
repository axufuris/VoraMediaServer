using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Application.Books;
using Vora.Application.Logging;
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
    private const int MostRuns = 4;
    private const double LeadIn = 1;
    private const string FolderPrefix = "book_";

    private static readonly TimeSpan SlowestSegment = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LookAgainAfter = TimeSpan.FromMilliseconds(100);

    /// <summary>One FFmpeg at work from a place on, in a folder of its own so that two never write the same file.</summary>
    private sealed class Run(Process process, string folder, int first)
    {
        public Process Process { get; } = process;
        public string Folder { get; } = folder;
        public int First { get; } = first;
        public int Latest { get; set; } = first - 1;
        public int Waiting { get; set; }
        public DateTime AskedAt { get; set; } = DateTime.UtcNow;
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<string, List<Run>> _runs = new(StringComparer.Ordinal);

    /// <summary>
    /// Two people can be at different places of the same stream, so each place someone waits for has a run.
    /// A run nobody waits for is stopped when another is needed: the parts it made stay, and a later request starts again in a moment.
    /// </summary>
    public async Task<string?> GetAsync(Guid bookId, IReadOnlyList<BookFile> files, AudiobookOutput output, int index, string transcodeFolder, CancellationToken cancellationToken = default)
    {
        using var inBook = logger.BeginScope(new LogSubject { Item = files.Count > 0 ? Path.GetFileName(files[0].Path) : null, ItemId = bookId, Job = ReadingJobs.Audio });
        var folder = Path.Combine(transcodeFolder, AppStorageFolders.AudioCacheFolderName, FolderPrefix + Fingerprint(bookId, files, output));
        var deadline = DateTime.UtcNow + SlowestSegment;
        var starts = 0;
        Run? waitingFor = null;

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (_lock)
                {
                    if (FindMade(folder, index) is { } made) return made;

                    var run = RunsOf(folder).Find(r => !r.Process.HasExited && Reaches(r, index));
                    if (run == null && MakeRoom(folder, waitingFor))
                    {
                        if (++starts > 2)
                        {
                            logger.LogWarning("FFmpeg made no audio for part {Index} of audiobook {BookId}.", index, bookId);
                            return null;
                        }
                        run = Start(folder, files, output, index);
                        if (run == null) return null;
                        RunsOf(folder).Add(run);
                    }
                    WaitFor(ref waitingFor, run);
                }

                if (DateTime.UtcNow > deadline)
                {
                    logger.LogWarning("Gave up waiting for part {Index} of audiobook {BookId}.", index, bookId);
                    return null;
                }
                await Task.Delay(LookAgainAfter, cancellationToken);
            }
        }
        finally
        {
            lock (_lock) WaitFor(ref waitingFor, null);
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
            foreach (var run in _runs.Values.SelectMany(runs => runs).ToList()) Stop(run);
            _runs.Clear();
        }
    }

    private List<Run> RunsOf(string folder)
    {
        if (!_runs.TryGetValue(folder, out var runs)) _runs[folder] = runs = [];
        return runs;
    }

    private string? FindMade(string folder, int index)
    {
        var name = $"{index}.ts";
        foreach (var run in RunsOf(folder))
        {
            var made = Path.Combine(run.Folder, name);
            if (!File.Exists(made)) continue;
            run.AskedAt = DateTime.UtcNow;
            return made;
        }
        return Directory.Exists(folder) ? Directory.EnumerateDirectories(folder).Select(each => Path.Combine(each, name)).FirstOrDefault(File.Exists) : null;
    }

    private static void WaitFor(ref Run? current, Run? next)
    {
        if (next != null) next.AskedAt = DateTime.UtcNow;
        if (ReferenceEquals(current, next)) return;
        if (current != null) current.Waiting--;
        if (next != null) next.Waiting++;
        current = next;
    }

    /// <summary>Stops the runs of a stream that nobody else waits for, and says whether another may start.</summary>
    private bool MakeRoom(string folder, Run? mine)
    {
        var runs = RunsOf(folder);
        foreach (var run in runs.Where(r => r.Process.HasExited || r.Waiting == (ReferenceEquals(r, mine) ? 1 : 0)).ToList())
        {
            Stop(run);
            runs.Remove(run);
        }
        return runs.Count < MostRuns;
    }

    private static bool Reaches(Run run, int index)
    {
        if (index < run.First) return false;
        while (File.Exists(Path.Combine(run.Folder, $"{run.Latest + 1}.ts"))) run.Latest++;
        return index <= run.Latest + ReachableAhead;
    }

    private Run? Start(string folder, IReadOnlyList<BookFile> files, AudiobookOutput output, int index)
    {
        try
        {
            SweepOldFolders(Path.GetDirectoryName(folder), folder);
            var own = Path.Combine(folder, $"{index}_{Guid.NewGuid():N}");
            Directory.CreateDirectory(own);
            var (list, skip) = ConcatFrom(files, index * AudiobookStreaming.SegmentSeconds * output.Speed);
            var listPath = Path.Combine(own, "files.txt");
            File.WriteAllText(listPath, list);

            var info = new ProcessStartInfo { FileName = ToolPaths.Ffmpeg, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in Arguments(own, listPath, skip, output, index)) info.ArgumentList.Add(argument);

            if (Process.Start(info) is not { } process) return null;
            var run = new Run(process, own, index);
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
                if (run.Waiting > 0 || DateTime.UtcNow - run.AskedAt < StopsAfter) continue;
                Stop(run);
                RunsOf(folder).Remove(run);
            }
        }

        var text = (await errors).Trim();
        if (text.Length > 0) logger.LogWarning("FFmpeg said while converting an audiobook: {Errors}", text);
    }

    private void Stop(Run run)
    {
        try
        {
            if (run.Process.HasExited) return;
            run.Process.Kill(entireProcessTree: true);
            run.Process.WaitForExit(TimeSpan.FromSeconds(5));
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
            if (string.Equals(old, keep, StringComparison.Ordinal) || _runs.GetValueOrDefault(old) is { Count: > 0 }) continue;
            try
            {
                if (LastUsed(old) < DateTime.UtcNow - KeptFor) Directory.Delete(old, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogDebug(ex, "Could not remove {Folder} yet.", old);
            }
        }
    }

    private static DateTime LastUsed(string folder) =>
        Directory.EnumerateDirectories(folder).Select(Directory.GetLastWriteTimeUtc).Append(Directory.GetLastWriteTimeUtc(folder)).Max();

    private static string Fingerprint(Guid bookId, IReadOnlyList<BookFile> files, AudiobookOutput output)
    {
        var seed = string.Join('\n', files.Select(f => $"{f.Path}|{LinkedFiles.SizeOnDisk(f.Path)}|{f.DurationSeconds.ToString(CultureInfo.InvariantCulture)}"));
        return $"{bookId:N}_{output.Kbps}_{(int)Math.Round(output.Speed * 100)}_{(int)Math.Round(AudiobookStreaming.SegmentSeconds * 1000)}_{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed)))[..16].ToLowerInvariant()}";
    }

    private static string Seconds(double seconds) => seconds.ToString("0.######", CultureInfo.InvariantCulture);
}
