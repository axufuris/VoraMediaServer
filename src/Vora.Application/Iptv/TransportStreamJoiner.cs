namespace Vora.Application.Iptv;

public sealed class TransportStreamJoiner
{
    public const int PacketSize = 188;
    public const long ClockRate = 90_000;

    private const byte SyncByte = 0x47;
    private const int NullPid = 0x1FFF;
    private const long Wrap = 1L << 33;
    private const long StartTime = 10 * ClockRate;
    private const long TaggedTolerance = ClockRate / 2;
    private const long UntaggedTolerance = ClockRate;
    private const long DefaultVideoStep = 3_000;
    private const long DefaultAudioStep = 2_880;
    private const int AdtsSamplesPerFrame = 1024;
    private const int SyncSearchLimit = 64 * 1024;

    private static readonly int[] AdtsSampleRates = [96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350];
    private static readonly byte[] VideoStreamTypes = [0x01, 0x02, 0x10, 0x1B, 0x24, 0x33, 0x42, 0xD1, 0xEA];
    private static readonly byte[] AudioStreamTypes = [0x03, 0x04, 0x0F, 0x11, 0x1C, 0x81, 0x87];
    private static readonly byte[] StreamIdsWithoutHeader = [0xBC, 0xBE, 0xBF, 0xF0, 0xF1, 0xF2, 0xF8, 0xFF];

    private readonly Dictionary<int, byte> _streamTypes = new();
    private readonly Dictionary<int, int> _continuity = new();
    private int _programMapPid = -1;
    private long? _offset;
    private long _end;
    private long _reference;
    private bool _realign;

    public sealed record Contents(bool HasVideo, bool HasAudio, bool Aligned = true);

    public bool Realigned { get; private set; }

    public long? VideoStart { get; private set; }

    public void MarkGap() => _realign = true;

    public static long Nearest(long ticks, long reference) => Unwrap(Wrapped(ticks), reference);

    public static long OnTheWire(long ticks) => Wrapped(ticks);

    public long? OnJoinedClock(long streamTicks) => _offset is { } offset ? Unwrap(Wrapped(streamTicks), _reference) + offset : null;

    public static long? FirstVideoPresentation(byte[] segment)
    {
        if (Packets(segment) is not { } packets) return null;
        var video = new TransportStreamJoiner().Measure(packets, out _).Values.Where(track => track.Timed && track.Kind == TrackKind.Video).ToList();
        return video.Count == 0 ? null : video.Min(track => track.MinPresentation);
    }

    public static Contents? Probe(byte[] segment)
    {
        if (Packets(segment) is not { } packets) return null;
        var tracks = new TransportStreamJoiner().Measure(packets, out _);
        var timed = tracks.Values.Where(track => track.Timed).ToList();
        if (timed.Count == 0) return null;

        var video = timed.Where(track => track.Kind == TrackKind.Video).Select(track => track.First).ToList();
        var audio = timed.Where(track => track.Kind == TrackKind.Audio).Select(track => track.First).ToList();
        var aligned = video.Count == 0 || audio.Count == 0 || Math.Abs(video.Min() - audio.Min()) <= ClockRate;
        return new Contents(video.Count > 0, audio.Count > 0, aligned);
    }

    public bool TryJoin(byte[] segment, bool discontinuity, out ArraySegment<byte> joined)
    {
        joined = default;
        Realigned = false;
        if (Packets(segment) is not { } packets) return false;

        var tracks = Measure(packets, out var reference);
        var timed = tracks.Values.Where(track => track.Timed && track.Kind != TrackKind.Other).ToList();
        if (timed.Count == 0) return false;

        var first = timed.Min(track => track.First);
        var tolerance = discontinuity ? TaggedTolerance : UntaggedTolerance;
        long offset;
        if (_offset is not { } current)
        {
            offset = StartTime - first;
        }
        else if (_realign || Math.Abs(first + current - _end) > tolerance)
        {
            offset = _end - first;
            Realigned = true;
        }
        else
        {
            offset = current;
        }

        Rewrite(packets, reference, offset);

        _offset = offset;
        _realign = false;
        _reference = reference;
        if (VideoStart is null && timed.Where(track => track.Kind == TrackKind.Video).Select(track => (long?)track.MinPresentation).Min() is { } videoFirst) VideoStart = videoFirst + offset;
        foreach (var track in timed) _end = Math.Max(_end, track.End() + offset);

        joined = packets;
        return true;
    }

    private static ArraySegment<byte>? Packets(byte[] segment)
    {
        var start = FindStart(segment);
        if (start < 0) return null;
        var length = (segment.Length - start) / PacketSize * PacketSize;
        if (length == 0) return null;
        return new ArraySegment<byte>(segment, start, length);
    }

    private static int FindStart(byte[] data)
    {
        var limit = Math.Min(data.Length - PacketSize, SyncSearchLimit);
        for (var index = 0; index <= limit; index++)
        {
            if (data[index] != SyncByte) continue;
            var second = index + PacketSize;
            var third = second + PacketSize;
            if ((second >= data.Length || data[second] == SyncByte) && (third >= data.Length || data[third] == SyncByte)) return index;
        }
        return -1;
    }

    private Dictionary<int, Track> Measure(ArraySegment<byte> packets, out long reference)
    {
        var buffer = packets.Array ?? [];
        var tracks = new Dictionary<int, Track>();
        long? segmentReference = null;

        for (var at = packets.Offset; at + PacketSize <= packets.Offset + packets.Count; at += PacketSize)
        {
            if (buffer[at] != SyncByte) continue;
            var pid = Pid(buffer, at);
            var unitStart = (buffer[at + 1] & 0x40) != 0;
            var payload = PayloadStart(buffer, at);
            if (payload < 0) continue;
            var end = at + PacketSize;

            if (pid == 0 && unitStart)
            {
                ReadProgramAssociation(buffer, payload, end);
                continue;
            }
            if (pid == _programMapPid && unitStart)
            {
                ReadProgramMap(buffer, payload, end);
                continue;
            }
            if (!_streamTypes.TryGetValue(pid, out var streamType)) continue;

            if (!tracks.TryGetValue(pid, out var track))
            {
                track = new Track(KindOf(streamType), streamType == 0x0F);
                tracks[pid] = track;
            }

            if (unitStart && ReadPesHeader(buffer, payload, end) is { } header)
            {
                track.StartPayload();
                if (header.DataStart < end) track.AppendPayload(buffer.AsSpan(header.DataStart, end - header.DataStart));
                if (header.Presentation is not { } presentationAt) continue;

                var presentationRaw = ReadTimestamp(buffer, presentationAt);
                long within = segmentReference ??= Unwrap(presentationRaw, _reference);
                var presentation = Unwrap(presentationRaw, within);
                var decode = header.Decode is { } decodeAt ? Unwrap(ReadTimestamp(buffer, decodeAt), within) : presentation;
                track.Add(presentation, decode);
            }
            else if (!unitStart)
            {
                track.AppendPayload(buffer.AsSpan(payload, end - payload));
            }
        }

        reference = segmentReference ?? _reference;
        return tracks;
    }

    private void Rewrite(ArraySegment<byte> packets, long reference, long offset)
    {
        var buffer = packets.Array ?? [];
        for (var at = packets.Offset; at + PacketSize <= packets.Offset + packets.Count; at += PacketSize)
        {
            if (buffer[at] != SyncByte) continue;
            var pid = Pid(buffer, at);
            if (pid == NullPid) continue;

            RenumberContinuity(buffer, at, pid);

            var control = (buffer[at + 3] >> 4) & 3;
            if ((control & 2) != 0 && buffer[at + 4] >= 7 && (buffer[at + 5] & 0x10) != 0)
            {
                WriteClockReference(buffer, at + 6, Unwrap(ReadClockReference(buffer, at + 6), reference) + offset);
            }

            var payload = PayloadStart(buffer, at);
            if (payload < 0 || (buffer[at + 1] & 0x40) == 0 || !_streamTypes.ContainsKey(pid)) continue;
            if (ReadPesHeader(buffer, payload, at + PacketSize) is not { } header) continue;

            if (header.Presentation is { } presentationAt)
            {
                WriteTimestamp(buffer, presentationAt, Unwrap(ReadTimestamp(buffer, presentationAt), reference) + offset);
            }
            if (header.Decode is { } decodeAt)
            {
                WriteTimestamp(buffer, decodeAt, Unwrap(ReadTimestamp(buffer, decodeAt), reference) + offset);
            }
        }
    }

    private void RenumberContinuity(byte[] buffer, int at, int pid)
    {
        var hasPayload = (buffer[at + 3] & 0x10) != 0;
        var counter = buffer[at + 3] & 0x0F;
        if (_continuity.TryGetValue(pid, out var last))
        {
            counter = hasPayload ? (last + 1) & 0x0F : last;
        }
        _continuity[pid] = counter;
        buffer[at + 3] = (byte)((buffer[at + 3] & 0xF0) | counter);
    }

    private void ReadProgramAssociation(byte[] buffer, int payload, int end)
    {
        var section = payload + 1 + buffer[payload];
        if (section + 8 > end) return;
        var sectionEnd = Math.Min(end, section + 3 + (((buffer[section + 1] & 0x0F) << 8) | buffer[section + 2]) - 4);
        for (var entry = section + 8; entry + 4 <= sectionEnd; entry += 4)
        {
            var program = (buffer[entry] << 8) | buffer[entry + 1];
            if (program == 0) continue;
            _programMapPid = ((buffer[entry + 2] & 0x1F) << 8) | buffer[entry + 3];
            return;
        }
    }

    private void ReadProgramMap(byte[] buffer, int payload, int end)
    {
        var section = payload + 1 + buffer[payload];
        if (section + 12 > end) return;
        var sectionEnd = Math.Min(end, section + 3 + (((buffer[section + 1] & 0x0F) << 8) | buffer[section + 2]) - 4);
        var entry = section + 12 + (((buffer[section + 10] & 0x0F) << 8) | buffer[section + 11]);

        var streams = new Dictionary<int, byte>();
        while (entry + 5 <= sectionEnd)
        {
            var pid = ((buffer[entry + 1] & 0x1F) << 8) | buffer[entry + 2];
            streams[pid] = buffer[entry];
            entry += 5 + (((buffer[entry + 3] & 0x0F) << 8) | buffer[entry + 4]);
        }
        if (streams.Count == 0) return;

        _streamTypes.Clear();
        foreach (var (pid, type) in streams) _streamTypes[pid] = type;
    }

    private sealed record PesHeader(int? Presentation, int? Decode, int DataStart);

    private static PesHeader? ReadPesHeader(byte[] buffer, int payload, int end)
    {
        if (payload + 9 > end || buffer[payload] != 0 || buffer[payload + 1] != 0 || buffer[payload + 2] != 1) return null;
        if (StreamIdsWithoutHeader.Contains(buffer[payload + 3])) return null;

        var flags = buffer[payload + 7];
        var dataStart = payload + 9 + buffer[payload + 8];
        int? presentation = (flags & 0x80) != 0 && payload + 14 <= end ? payload + 9 : null;
        int? decode = (flags & 0xC0) == 0xC0 && payload + 19 <= end ? payload + 14 : null;
        return new PesHeader(presentation, decode, Math.Min(dataStart, end));
    }

    private static int Pid(byte[] buffer, int at) => ((buffer[at + 1] & 0x1F) << 8) | buffer[at + 2];

    private static int PayloadStart(byte[] buffer, int at)
    {
        var control = (buffer[at + 3] >> 4) & 3;
        if ((control & 1) == 0) return -1;
        var payload = at + 4;
        if ((control & 2) != 0) payload += 1 + buffer[at + 4];
        return payload < at + PacketSize ? payload : -1;
    }

    private static TrackKind KindOf(byte streamType) =>
        VideoStreamTypes.Contains(streamType) ? TrackKind.Video
        : AudioStreamTypes.Contains(streamType) ? TrackKind.Audio
        : TrackKind.Other;

    private static long Unwrap(long raw, long reference) => raw + (long)Math.Round((reference - raw) / (double)Wrap) * Wrap;

    private static long Wrapped(long value) => ((value % Wrap) + Wrap) % Wrap;

    private static long ReadTimestamp(byte[] buffer, int at) =>
        ((long)(buffer[at] & 0x0E) << 29) | ((long)buffer[at + 1] << 22) | ((long)(buffer[at + 2] & 0xFE) << 14) | ((long)buffer[at + 3] << 7) | ((long)buffer[at + 4] >> 1);

    private static void WriteTimestamp(byte[] buffer, int at, long value)
    {
        var timestamp = Wrapped(value);
        buffer[at] = (byte)((buffer[at] & 0xF1) | (int)((timestamp >> 29) & 0x0E));
        buffer[at + 1] = (byte)(timestamp >> 22);
        buffer[at + 2] = (byte)(((timestamp >> 14) & 0xFE) | 1);
        buffer[at + 3] = (byte)(timestamp >> 7);
        buffer[at + 4] = (byte)(((timestamp << 1) & 0xFE) | 1);
    }

    private static long ReadClockReference(byte[] buffer, int at) =>
        ((long)buffer[at] << 25) | ((long)buffer[at + 1] << 17) | ((long)buffer[at + 2] << 9) | ((long)buffer[at + 3] << 1) | ((long)buffer[at + 4] >> 7);

    private static void WriteClockReference(byte[] buffer, int at, long value)
    {
        var clock = Wrapped(value);
        buffer[at] = (byte)(clock >> 25);
        buffer[at + 1] = (byte)(clock >> 17);
        buffer[at + 2] = (byte)(clock >> 9);
        buffer[at + 3] = (byte)(clock >> 1);
        buffer[at + 4] = (byte)((int)((clock & 1) << 7) | (buffer[at + 4] & 0x7F));
    }

    private enum TrackKind
    {
        Video,
        Audio,
        Other
    }

    private sealed class Track(TrackKind kind, bool adts)
    {
        private readonly MemoryStream? _lastPayload = adts ? new MemoryStream() : null;

        public TrackKind Kind { get; } = kind;
        public bool Timed { get; private set; }
        public long First { get; private set; }
        public long MinPresentation { get; private set; }
        private long LastDecode { get; set; }
        private long LastPresentation { get; set; }
        private long MaxPresentation { get; set; }
        private long MinDecodeStep { get; set; }
        private long MaxPresentationStep { get; set; }

        public void StartPayload() => _lastPayload?.SetLength(0);

        public void AppendPayload(ReadOnlySpan<byte> data) => _lastPayload?.Write(data);

        public void Add(long presentation, long decode)
        {
            if (!Timed)
            {
                Timed = true;
                First = decode;
                MinPresentation = presentation;
                MaxPresentation = presentation;
            }
            else
            {
                var decodeStep = decode - LastDecode;
                if (decodeStep > 0 && (MinDecodeStep == 0 || decodeStep < MinDecodeStep)) MinDecodeStep = decodeStep;
                MaxPresentationStep = Math.Max(MaxPresentationStep, presentation - LastPresentation);
                First = Math.Min(First, decode);
                MinPresentation = Math.Min(MinPresentation, presentation);
                MaxPresentation = Math.Max(MaxPresentation, presentation);
            }
            LastDecode = decode;
            LastPresentation = presentation;
        }

        public long End() => Kind switch
        {
            TrackKind.Video => MaxPresentation + (MinDecodeStep > 0 ? MinDecodeStep : DefaultVideoStep),
            _ => LastPresentation + LastPayloadDuration()
        };

        private long LastPayloadDuration()
        {
            if (_lastPayload is not null && CountAdtsFrames(_lastPayload.GetBuffer().AsSpan(0, (int)_lastPayload.Length)) is { Frames: > 0 } adts)
            {
                return (long)adts.Frames * AdtsSamplesPerFrame * ClockRate / adts.SampleRate;
            }
            return MaxPresentationStep > 0 ? MaxPresentationStep : DefaultAudioStep;
        }
    }

    private static (int Frames, int SampleRate) CountAdtsFrames(ReadOnlySpan<byte> data)
    {
        var frames = 0;
        var sampleRate = 0;
        var index = 0;
        while (index + 7 <= data.Length && data[index] == 0xFF && (data[index + 1] & 0xF0) == 0xF0)
        {
            var frameLength = ((data[index + 3] & 0x03) << 11) | (data[index + 4] << 3) | (data[index + 5] >> 5);
            var rateIndex = (data[index + 2] >> 2) & 0x0F;
            if (frameLength < 7 || rateIndex >= AdtsSampleRates.Length) break;
            sampleRate = AdtsSampleRates[rateIndex];
            frames += (data[index + 6] & 0x03) + 1;
            index += frameLength;
        }
        return (frames, sampleRate);
    }
}
