namespace Vora.Application.Tests.Iptv;

public static class TransportStreamSample
{
    public const int VideoPid = 256;
    public const int AudioPid = 257;
    public const long FrameTicks = 3_000;
    public const long ReorderTicks = 6_000;
    public const int AdtsFramesPerPes = 4;
    public const long AdtsFrameTicks = 1_920;
    public const long AudioPesTicks = AdtsFramesPerPes * AdtsFrameTicks;

    private const int PacketSize = 188;
    private const int ProgramMapPid = 4096;
    private const int AdtsFrameBytes = 50;

    public sealed record Pes(int Pid, long Presentation, long? Decode, int ContinuityCounter);

    public sealed record Packet(int Pid, int ContinuityCounter, bool HasPayload, long? ClockReference);

    public static byte[] Segment(long start, int videoFrames, bool withAudio = true, long audioLead = 0, long audioTail = 0)
    {
        var counters = new Dictionary<int, int>();
        var packets = new List<byte[]>
        {
            Psi(0, counters, ProgramAssociation()),
            Psi(ProgramMapPid, counters, ProgramMap(withAudio))
        };

        var videoEnd = start + videoFrames * FrameTicks;
        var audioStart = start - audioLead;
        var audioEnd = videoEnd + audioTail;
        var audio = withAudio ? (int)Math.Ceiling((audioEnd - audioStart) / (double)AudioPesTicks) : 0;
        var nextAudio = 0;

        for (var frame = 0; frame < videoFrames; frame++)
        {
            var decode = start + frame * FrameTicks;
            while (nextAudio < audio && audioStart + nextAudio * AudioPesTicks <= decode)
            {
                packets.AddRange(PesPackets(AudioPid, counters, audioStart + nextAudio * AudioPesTicks, null, AdtsPayload(), null));
                nextAudio++;
            }
            packets.AddRange(PesPackets(VideoPid, counters, decode + ReorderTicks, decode, new byte[60 + frame % 7], frame == 0 ? decode : null));
        }
        for (; nextAudio < audio; nextAudio++)
        {
            packets.AddRange(PesPackets(AudioPid, counters, audioStart + nextAudio * AudioPesTicks, null, AdtsPayload(), null));
        }

        return packets.SelectMany(packet => packet).ToArray();
    }

    public static List<Pes> Timestamps(byte[] stream)
    {
        var found = new List<Pes>();
        for (var at = 0; at + PacketSize <= stream.Length; at += PacketSize)
        {
            var pid = ((stream[at + 1] & 0x1F) << 8) | stream[at + 2];
            if ((pid != VideoPid && pid != AudioPid) || (stream[at + 1] & 0x40) == 0) continue;
            var payload = PayloadStart(stream, at);
            if (payload < 0 || stream[payload] != 0 || stream[payload + 1] != 0 || stream[payload + 2] != 1) continue;

            var flags = stream[payload + 7];
            var presentation = Read(stream, payload + 9);
            long? decode = (flags & 0xC0) == 0xC0 ? Read(stream, payload + 14) : null;
            found.Add(new Pes(pid, presentation, decode, stream[at + 3] & 0x0F));
        }
        return found;
    }

    public static List<Packet> Packets(byte[] stream)
    {
        var found = new List<Packet>();
        for (var at = 0; at + PacketSize <= stream.Length; at += PacketSize)
        {
            var pid = ((stream[at + 1] & 0x1F) << 8) | stream[at + 2];
            var control = (stream[at + 3] >> 4) & 3;
            long? clock = (control & 2) != 0 && stream[at + 4] >= 7 && (stream[at + 5] & 0x10) != 0
                ? ((long)stream[at + 6] << 25) | ((long)stream[at + 7] << 17) | ((long)stream[at + 8] << 9) | ((long)stream[at + 9] << 1) | ((long)stream[at + 10] >> 7)
                : null;
            found.Add(new Packet(pid, stream[at + 3] & 0x0F, (control & 1) != 0, clock));
        }
        return found;
    }

    private static int PayloadStart(byte[] stream, int at)
    {
        var control = (stream[at + 3] >> 4) & 3;
        if ((control & 1) == 0) return -1;
        return (control & 2) != 0 ? at + 5 + stream[at + 4] : at + 4;
    }

    private static long Read(byte[] buffer, int at) =>
        ((long)(buffer[at] & 0x0E) << 29) | ((long)buffer[at + 1] << 22) | ((long)(buffer[at + 2] & 0xFE) << 14) | ((long)buffer[at + 3] << 7) | ((long)buffer[at + 4] >> 1);

    private static byte[] AdtsPayload()
    {
        var payload = new byte[AdtsFramesPerPes * AdtsFrameBytes];
        for (var frame = 0; frame < AdtsFramesPerPes; frame++)
        {
            var at = frame * AdtsFrameBytes;
            payload[at] = 0xFF;
            payload[at + 1] = 0xF1;
            payload[at + 2] = 0x4C;
            payload[at + 3] = (byte)(0x80 | ((AdtsFrameBytes >> 11) & 0x03));
            payload[at + 4] = (byte)((AdtsFrameBytes >> 3) & 0xFF);
            payload[at + 5] = (byte)(((AdtsFrameBytes & 0x07) << 5) | 0x1F);
            payload[at + 6] = 0xFC;
        }
        return payload;
    }

    private static byte[] ProgramAssociation() =>
    [
        0x00, 0xB0, 0x0D, 0x00, 0x01, 0xC1, 0x00, 0x00,
        0x00, 0x01, (byte)(0xE0 | (ProgramMapPid >> 8)), (byte)(ProgramMapPid & 0xFF),
        0x00, 0x00, 0x00, 0x00
    ];

    private static byte[] ProgramMap(bool withAudio)
    {
        var streams = new List<byte> { 0x1B, (byte)(0xE0 | (VideoPid >> 8)), (byte)(VideoPid & 0xFF), 0xF0, 0x00 };
        if (withAudio) streams.AddRange([0x0F, (byte)(0xE0 | (AudioPid >> 8)), (byte)(AudioPid & 0xFF), 0xF0, 0x00]);
        var length = 9 + streams.Count + 4;
        var section = new List<byte>
        {
            0x02, (byte)(0xB0 | (length >> 8)), (byte)length, 0x00, 0x01, 0xC1, 0x00, 0x00,
            (byte)(0xE0 | (VideoPid >> 8)), (byte)(VideoPid & 0xFF), 0xF0, 0x00
        };
        section.AddRange(streams);
        section.AddRange([0x00, 0x00, 0x00, 0x00]);
        return section.ToArray();
    }

    private static byte[] Psi(int pid, Dictionary<int, int> counters, byte[] section)
    {
        var payload = new byte[section.Length + 1];
        section.CopyTo(payload, 1);
        return TsPacket(pid, counters, true, payload, null);
    }

    private static IEnumerable<byte[]> PesPackets(int pid, Dictionary<int, int> counters, long presentation, long? decode, byte[] data, long? clockReference)
    {
        var header = new List<byte> { 0x00, 0x00, 0x01, (byte)(pid == VideoPid ? 0xE0 : 0xC0), 0x00, 0x00, 0x80 };
        header.Add((byte)(decode is null ? 0x80 : 0xC0));
        header.Add((byte)(decode is null ? 5 : 10));
        header.AddRange(Timestamp(decode is null ? 0x20 : 0x30, presentation));
        if (decode is { } value) header.AddRange(Timestamp(0x10, value));
        var pes = header.Concat(data).ToArray();

        var offset = 0;
        var first = true;
        while (offset < pes.Length)
        {
            var room = 184 - (first && clockReference is not null ? 8 : 0);
            var take = Math.Min(room, pes.Length - offset);
            yield return TsPacket(pid, counters, first, pes.AsSpan(offset, take).ToArray(), first ? clockReference : null);
            offset += take;
            first = false;
        }
    }

    private static byte[] TsPacket(int pid, Dictionary<int, int> counters, bool unitStart, byte[] payload, long? clockReference)
    {
        var counter = counters.TryGetValue(pid, out var last) ? (last + 1) & 0x0F : 0;
        counters[pid] = counter;

        var packet = new byte[PacketSize];
        packet[0] = 0x47;
        packet[1] = (byte)((unitStart ? 0x40 : 0) | (pid >> 8));
        packet[2] = (byte)pid;

        var adaptation = clockReference is not null || payload.Length < 184;
        if (!adaptation)
        {
            packet[3] = (byte)(0x10 | counter);
            payload.CopyTo(packet, 4);
            return packet;
        }

        var adaptationLength = 183 - payload.Length;
        packet[3] = (byte)(0x30 | counter);
        packet[4] = (byte)adaptationLength;
        if (adaptationLength > 0)
        {
            packet[5] = (byte)(clockReference is null ? 0x00 : 0x10);
            for (var index = 6; index < 5 + adaptationLength; index++) packet[index] = 0xFF;
            if (clockReference is { } clock)
            {
                packet[6] = (byte)(clock >> 25);
                packet[7] = (byte)(clock >> 17);
                packet[8] = (byte)(clock >> 9);
                packet[9] = (byte)(clock >> 1);
                packet[10] = (byte)(((clock & 1) << 7) | 0x7E);
                packet[11] = 0x00;
            }
        }
        payload.CopyTo(packet, 5 + adaptationLength);
        return packet;
    }

    private static byte[] Timestamp(int prefix, long value)
    {
        var wrapped = ((value % (1L << 33)) + (1L << 33)) % (1L << 33);
        return
        [
            (byte)(prefix | (int)((wrapped >> 29) & 0x0E) | 1),
            (byte)(wrapped >> 22),
            (byte)(((wrapped >> 14) & 0xFE) | 1),
            (byte)(wrapped >> 7),
            (byte)(((wrapped << 1) & 0xFE) | 1)
        ];
    }
}
