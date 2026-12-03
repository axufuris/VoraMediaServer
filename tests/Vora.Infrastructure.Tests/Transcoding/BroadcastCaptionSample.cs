namespace Vora.Infrastructure.Tests.Transcoding;

// A transport stream whose H.264 carries CEA-608 captions the way a broadcast does: an
// ATSC A/53 "GA94" user-data SEI ahead of every picture. FFmpeg has no caption encoder,
// so the SEI is written into the Annex B stream by hand and the result muxed to MPEG-TS.
internal static class BroadcastCaptionSample
{
    private static readonly byte[] CaptionSei =
    [
        0x00, 0x00, 0x00, 0x01, 0x06,
        0x04, 0x11,
        0xB5, 0x00, 0x31, 0x47, 0x41, 0x39, 0x34, 0x03,
        0x42, 0xFF, 0xFC, 0x94, 0x20, 0xFD, 0x80, 0x80, 0xFF,
        0x80,
    ];

    public static async Task<string> CreateAsync(string folder, int seconds, CancellationToken cancellationToken)
    {
        var plain = Path.Combine(folder, "plain.h264");
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", $"testsrc2=size=640x360:rate=25:duration={seconds}",
            "-c:v", "libx264", "-preset", "veryfast", "-g", "50", "-bf", "0", "-f", "h264", plain);

        var captioned = Path.Combine(folder, "captioned.h264");
        await File.WriteAllBytesAsync(captioned, WithCaptionsOnEveryPicture(await File.ReadAllBytesAsync(plain, cancellationToken)), cancellationToken);

        var path = Path.Combine(folder, "captioned.ts");
        await FfmpegTool.RunAsync(cancellationToken,
            "-framerate", "25", "-f", "h264", "-i", captioned,
            "-f", "lavfi", "-i", $"sine=duration={seconds}",
            "-map", "0:v", "-map", "1:a", "-c:v", "copy", "-c:a", "aac", "-f", "mpegts", path);
        return path;
    }

    private static byte[] WithCaptionsOnEveryPicture(byte[] annexB)
    {
        var units = NalUnits(annexB);
        var output = new List<byte>(annexB.Length + units.Count * CaptionSei.Length);
        for (var i = 0; i < units.Count; i++)
        {
            var (start, header) = units[i];
            var end = i + 1 < units.Count ? units[i + 1].Start : annexB.Length;
            var type = annexB[header] & 0x1F;
            var firstSliceOfPicture = (type == 1 || type == 5) && header + 1 < end && (annexB[header + 1] & 0x80) != 0;
            if (firstSliceOfPicture) output.AddRange(CaptionSei);
            output.AddRange(annexB.AsSpan(start, end - start).ToArray());
        }
        return output.ToArray();
    }

    private static List<(int Start, int Header)> NalUnits(byte[] data)
    {
        var units = new List<(int Start, int Header)>();
        for (var i = 0; i + 3 < data.Length; i++)
        {
            if (data[i] != 0 || data[i + 1] != 0) continue;
            if (data[i + 2] == 1)
            {
                var start = i > 0 && data[i - 1] == 0 ? i - 1 : i;
                units.Add((start, i + 3));
                i += 2;
            }
        }
        return units;
    }
}
