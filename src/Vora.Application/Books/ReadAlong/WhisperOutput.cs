using System.Text;
using System.Text.Json;

namespace Vora.Application.Books.ReadAlong;

public static class WhisperOutput
{
    private const double LongestWord = 2;
    private const double Lateness = 0.15;

    public static IReadOnlyList<SpokenWord> Words(byte[] json, double startSeconds)
    {
        var words = new List<SpokenWord>();
        var latest = 0d;
        using var document = JsonDocument.Parse(Encoding.Latin1.GetString(json));
        foreach (var segment in document.RootElement.GetProperty("transcription").EnumerateArray())
        {
            var (text, times, end) = Read(segment);
            foreach (var word in SpokenText.Words(text))
            {
                var begin = Math.Max(latest, times[word.Start]);
                var stop = word.End < times.Length ? times[word.End] : end;
                words.Add(new SpokenWord(word.Key, Rounded(startSeconds + begin), Rounded(startSeconds + Math.Clamp(stop, begin, begin + LongestWord))));
                latest = begin;
            }
        }
        return words;
    }

    private static (string Text, double[] Times, double End) Read(JsonElement segment)
    {
        var bytes = new List<byte>();
        var byteTimes = new List<double>();
        foreach (var token in segment.GetProperty("tokens").EnumerateArray())
        {
            var part = token.GetProperty("text").GetString() ?? "";
            if (part.StartsWith("[_", StringComparison.Ordinal) || part.StartsWith("<|", StringComparison.Ordinal)) continue;
            var timed = token.TryGetProperty("t_dtw", out var exact) ? exact.GetDouble() : -1;
            var begin = timed >= 0 ? Math.Max(0, timed / 100 - Lateness) : token.GetProperty("offsets").GetProperty("from").GetDouble() / 1000;
            foreach (var value in Encoding.Latin1.GetBytes(part))
            {
                bytes.Add(value);
                byteTimes.Add(begin);
            }
        }

        var raw = bytes.ToArray();
        var text = new StringBuilder();
        var times = new List<double>();
        for (var at = 0; at < raw.Length;)
        {
            Rune.DecodeFromUtf8(raw.AsSpan(at), out var rune, out var length);
            text.Append(rune.ToString());
            for (var unit = 0; unit < rune.Utf16SequenceLength; unit++) times.Add(byteTimes[at]);
            at += length;
        }
        return (text.ToString(), times.ToArray(), segment.GetProperty("offsets").GetProperty("to").GetDouble() / 1000);
    }

    private static double Rounded(double seconds) => Math.Round(seconds, 2);
}
