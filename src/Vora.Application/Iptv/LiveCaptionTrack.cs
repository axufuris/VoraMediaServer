using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Iptv;

public interface ILiveCaptionSink
{
    void Started(long joinedVideoStart);

    void Add(IReadOnlyList<LiveCaptionCue> cues);
}

public sealed partial class LiveCaptionTrack
{
    public const string PlaylistFileName = "subs.m3u8";

    private const string SegmentPrefix = "sub_";
    private const string SegmentExtension = ".vtt";
    private const string SegmentNumberFormat = "000";
    private static readonly long KeptBehind = 60 * TransportStreamJoiner.ClockRate;

    private readonly string _sessionPath;
    private readonly string _mediaPlaylistPath;
    private readonly ILogger _logger;
    private readonly List<Run> _runs = [];
    private readonly Dictionary<int, long> _segmentStarts = new();
    private readonly HashSet<int> _written = [];
    private readonly SemaphoreSlim _updating = new(1, 1);
    private string? _lastPlaylist;

    public LiveCaptionTrack(string sessionPath, string mediaPlaylistFileName, LiveSubtitles subtitles, ILogger logger)
    {
        _sessionPath = sessionPath;
        _mediaPlaylistPath = Path.Combine(sessionPath, mediaPlaylistFileName);
        Subtitles = subtitles;
        _logger = logger;
    }

    public LiveSubtitles Subtitles { get; }

    public bool HasPlaylist => File.Exists(Path.Combine(_sessionPath, PlaylistFileName));

    public ILiveCaptionSink BeginRun()
    {
        lock (_runs)
        {
            var run = new Run(NextSegmentNumber());
            _runs.Add(run);
            return run;
        }
    }

    public async Task UpdateAsync(CancellationToken cancellationToken = default)
    {
        await _updating.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_mediaPlaylistPath)) return;
            var media = await File.ReadAllTextAsync(_mediaPlaylistPath, cancellationToken);
            var mirrored = await MirrorAsync(media, cancellationToken);
            if (mirrored == _lastPlaylist) return;

            await WriteAtomicallyAsync(PlaylistFileName, mirrored, cancellationToken);
            _lastPlaylist = mirrored;
        }
        finally
        {
            _updating.Release();
        }
    }

    public static async Task RunAsync(LiveCaptionTrack track, Func<bool> active, TimeSpan interval, CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested && active() && Directory.Exists(track._sessionPath))
        {
            try
            {
                await track.UpdateAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                track._logger.LogDebug("Could not update the live subtitle playlist ({Error}).", ex.GetType().Name);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await Task.Delay(interval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task<string> MirrorAsync(string media, CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        var listed = new List<int>();
        foreach (var raw in media.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#'))
            {
                if (!line.StartsWith("#EXT-X-ENDLIST", StringComparison.Ordinal) || listed.Count > 0) output.Append(line).Append('\n');
                continue;
            }
            if (SegmentNumber(line) is not { } number || !await EnsureSegmentAsync(number, cancellationToken))
            {
                return Truncated(output);
            }
            listed.Add(number);
            output.Append(SegmentName(number)).Append('\n');
        }

        if (listed.Count > 0) RemoveUnlisted(listed.Min());
        return output.ToString();
    }

    private static string Truncated(StringBuilder output)
    {
        var text = output.ToString();
        var lastSegment = text.LastIndexOf(SegmentExtension + "\n", StringComparison.Ordinal);
        if (lastSegment >= 0) return text[..(lastSegment + SegmentExtension.Length + 1)];

        var firstEntry = new[] { text.IndexOf("#EXTINF:", StringComparison.Ordinal), text.IndexOf("#EXT-X-DISCONTINUITY\n", StringComparison.Ordinal) }
            .Where(at => at >= 0)
            .DefaultIfEmpty(text.Length)
            .Min();
        return text[..firstEntry];
    }

    private async Task<bool> EnsureSegmentAsync(int number, CancellationToken cancellationToken)
    {
        if (_written.Contains(number)) return true;
        if (await SegmentStartAsync(number, cancellationToken) is not { } start) return false;

        var run = RunOf(number);
        var end = await SegmentEndAsync(number, start, cancellationToken);
        var shift = run is null ? null : await ShiftOfAsync(run, cancellationToken);
        var cues = run is not null && shift is { } offset ? run.Overlapping(start - offset, end - offset).Select(cue => cue with { Start = cue.Start + offset, End = cue.End + offset }).ToList() : [];

        await WriteAtomicallyAsync(SegmentName(number), Document(start, end, cues), cancellationToken);
        _written.Add(number);
        if (run is not null && shift is { } done) run.Forget(start - done - KeptBehind);
        return true;
    }

    private static string Document(long segmentStart, long segmentEnd, IReadOnlyList<LiveCaptionCue> cues)
    {
        var text = new StringBuilder();
        text.Append("WEBVTT\n");
        text.Append(CultureInfo.InvariantCulture, $"X-TIMESTAMP-MAP=MPEGTS:{TransportStreamJoiner.OnTheWire(segmentStart)},LOCAL:00:00:00.000\n");
        foreach (var cue in cues)
        {
            var from = Math.Max(0, cue.Start - segmentStart);
            var to = (segmentEnd > segmentStart ? Math.Min(cue.End, segmentEnd) : cue.End) - segmentStart;
            if (to <= from) continue;
            text.Append('\n').Append(WebVttCues.Timestamp(from)).Append(" --> ").Append(WebVttCues.Timestamp(to));
            if (cue.Settings.Length > 0) text.Append(' ').Append(cue.Settings);
            text.Append('\n').Append(cue.Text).Append('\n');
        }
        return text.ToString();
    }

    private Run? RunOf(int number)
    {
        lock (_runs)
        {
            return _runs.LastOrDefault(run => run.FirstSegment <= number);
        }
    }

    private async Task<long?> ShiftOfAsync(Run run, CancellationToken cancellationToken)
    {
        if (run.Shift is { } known) return known;
        if (run.JoinedVideoStart is not { } joinedStart) return null;

        var first = _segmentStarts.Keys.Where(number => number >= run.FirstSegment).DefaultIfEmpty(run.FirstSegment).Min();
        if (await SegmentStartAsync(first, cancellationToken) is not { } outputStart) return null;

        run.Shift = outputStart - joinedStart;
        return run.Shift;
    }

    private async Task<long?> SegmentStartAsync(int number, CancellationToken cancellationToken)
    {
        if (_segmentStarts.TryGetValue(number, out var known)) return known;

        var path = Path.Combine(_sessionPath, MediaSegmentName(number));
        if (!File.Exists(path)) return null;
        var data = await File.ReadAllBytesAsync(path, cancellationToken);
        var previous = _segmentStarts.Where(pair => pair.Key < number).OrderByDescending(pair => pair.Key).Select(pair => ((int Number, long Start)?)(pair.Key, pair.Value)).FirstOrDefault();
        long start;
        if (TransportStreamJoiner.FirstVideoPresentation(data) is { } first) start = TransportStreamJoiner.Nearest(first, previous?.Start ?? first);
        else if (previous is { } before && DurationOf(before.Number) is { } duration) start = before.Start + duration;
        else return null;
        _segmentStarts[number] = start;
        return start;
    }

    private async Task<long> SegmentEndAsync(int number, long start, CancellationToken cancellationToken) =>
        await SegmentStartAsync(number + 1, cancellationToken) is { } next && next > start
            ? next
            : start + DurationOf(number) ?? start;

    private long? DurationOf(int number)
    {
        if (!File.Exists(_mediaPlaylistPath)) return null;
        string? extinf = null;
        foreach (var raw in File.ReadLines(_mediaPlaylistPath))
        {
            var line = raw.Trim();
            if (line.StartsWith("#EXTINF:", StringComparison.Ordinal)) extinf = line["#EXTINF:".Length..].Split(',')[0];
            else if (line.Length > 0 && !line.StartsWith('#') && SegmentNumber(line) == number)
            {
                return double.TryParse(extinf, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ? (long)(seconds * TransportStreamJoiner.ClockRate) : null;
            }
        }
        return null;
    }

    private int NextSegmentNumber()
    {
        if (!File.Exists(_mediaPlaylistPath)) return 0;
        var highest = File.ReadLines(_mediaPlaylistPath).Select(line => SegmentNumber(line.Trim())).Max();
        return (highest ?? -1) + 1;
    }

    private void RemoveUnlisted(int oldestListed)
    {
        foreach (var number in _written.Where(number => number < oldestListed).ToList())
        {
            try
            {
                File.Delete(Path.Combine(_sessionPath, SegmentName(number)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug("Could not remove live subtitle segment {Number}.", number);
                continue;
            }
            _written.Remove(number);
            _segmentStarts.Remove(number);
        }
    }

    private async Task WriteAtomicallyAsync(string fileName, string text, CancellationToken cancellationToken)
    {
        var path = Path.Combine(_sessionPath, fileName);
        var temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, text, cancellationToken);
        File.Move(temporary, path, overwrite: true);
    }

    private static string SegmentName(int number) => SegmentPrefix + number.ToString(SegmentNumberFormat, CultureInfo.InvariantCulture) + SegmentExtension;

    private static string MediaSegmentName(int number) => "seg_" + number.ToString(SegmentNumberFormat, CultureInfo.InvariantCulture) + ".ts";

    private static int? SegmentNumber(string uri) =>
        MediaSegment().Match(uri) is { Success: true } match && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    [GeneratedRegex(@"^seg_(\d+)\.ts$")]
    private static partial Regex MediaSegment();

    private sealed class Run(int firstSegment) : ILiveCaptionSink
    {
        private readonly List<LiveCaptionCue> _cues = [];

        public int FirstSegment { get; } = firstSegment;

        public long? JoinedVideoStart { get; private set; }

        public long? Shift { get; set; }

        public void Started(long joinedVideoStart) => JoinedVideoStart ??= joinedVideoStart;

        public void Add(IReadOnlyList<LiveCaptionCue> cues)
        {
            lock (_cues)
            {
                foreach (var cue in cues)
                {
                    if (!_cues.Any(known => known.Start == cue.Start && known.End == cue.End && known.Text == cue.Text)) _cues.Add(cue);
                }
            }
        }

        public List<LiveCaptionCue> Overlapping(long from, long to)
        {
            lock (_cues)
            {
                return _cues.Where(cue => cue.Start < to && cue.End > from).OrderBy(cue => cue.Start).ToList();
            }
        }

        public void Forget(long endedBefore)
        {
            lock (_cues)
            {
                _cues.RemoveAll(cue => cue.End < endedBefore);
            }
        }
    }
}
