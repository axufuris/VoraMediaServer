namespace Vora.Application.Books.Reading;

internal static class NarrationSoundFormat
{
    private const int TagHeader = 10;
    private const int MostPadding = 64 * 1024;

    public static string? ExtensionFor(Stream sound)
    {
        var start = new byte[12];
        if (sound.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length) return null;
        if (start.AsSpan(4, 4).SequenceEqual("ftyp"u8)) return ".m4a";
        if (start.AsSpan(0, 4).SequenceEqual("OggS"u8)) return ".ogg";

        long at = 0;
        while (start.AsSpan(0, 3).SequenceEqual("ID3"u8))
        {
            at += TagHeader + ((start[6] & 0x7F) << 21 | (start[7] & 0x7F) << 14 | (start[8] & 0x7F) << 7 | start[9] & 0x7F);
            sound.Position = at;
            if (sound.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length) return null;
        }

        sound.Position = at;
        for (var skipped = 0; skipped < MostPadding; skipped++)
        {
            var value = sound.ReadByte();
            if (value == 0) continue;
            var next = sound.ReadByte();
            if (value != 0xFF || next < 0 || (next & 0xE0) != 0xE0) return null;
            return (next & 0xF6) == 0xF0 ? ".aac" : ".mp3";
        }
        return null;
    }
}
