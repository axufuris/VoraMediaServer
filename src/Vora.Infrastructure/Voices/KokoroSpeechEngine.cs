using System.Collections.Frozen;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Vora.Application.Voices;

namespace Vora.Infrastructure.Voices;

public sealed class KokoroSpeechEngine : ISpeechEngine, IDisposable
{
    private const string Sounds = "$;:,.!?··—…\"()“” \u0303ʣʥʦʨᵝꭧAI·····O·Q·ST··W·Yᵊabcdef·hijklmnopqrstuvwxyzɑɐɒæ··βɔɕç·ɖðʤə·ɚɛɜ··ɟ·ɡ······ɥ·ɨɪʝ······ɯɰŋɳɲɴø·ɸθœ··ɹ·ɾɻ·ʁɽʂʃʈʧ·ʊʋ·ʌɣɤ·χʎ···ʒʔ·······ˈˌː···ʰ·ʲ····↓·→↗↘···ᵻ";
    private const char Unused = '·';
    private const int StyleSize = 256;
    private const int MostSounds = 509;
    private const int Cores = 4;

    private static readonly FrozenDictionary<char, long> Numbers = Sounds
        .Select((sound, number) => (sound, number))
        .Where(pair => pair.sound != Unused)
        .ToFrozenDictionary(pair => pair.sound, pair => (long)pair.number);

    private readonly Lock _gate = new();
    private (string Path, InferenceSession Session)? _speaker;

    public bool CanSay(char sound) => Numbers.ContainsKey(sound);

    public Task<SpokenSounds> SpeakAsync(string sounds, double speed, VoiceFiles files, CancellationToken cancellationToken = default) =>
        Task.Run(() => Speak(sounds, speed, files), cancellationToken);

    public void Dispose()
    {
        _speaker?.Session.Dispose();
        _speaker = null;
    }

    private SpokenSounds Speak(string sounds, double speed, VoiceFiles files)
    {
        lock (_gate)
        {
            var style = MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(files.Voice)).ToArray();
            var session = Opened(files.Speaker);
            var samples = new List<float>();
            var starts = new List<double>(sounds.Length + 1);
            for (var from = 0; from < sounds.Length; from += MostSounds)
            {
                var part = sounds.AsSpan(from, Math.Min(MostSounds, sounds.Length - from));
                var (spoken, lengths) = Run(session, part, style, speed);
                var second = (double)spoken.Length / lengths.Sum() / SpokenSounds.SamplesPerSecond;
                var at = (double)samples.Count / SpokenSounds.SamplesPerSecond + lengths[0] * second;
                for (var sound = 0; sound < part.Length; sound++)
                {
                    starts.Add(at);
                    at += lengths[sound + 1] * second;
                }
                samples.AddRange(spoken);
                if (from + part.Length == sounds.Length) starts.Add(at);
            }
            return new SpokenSounds(samples.ToArray(), starts);
        }
    }

    private static (float[] Samples, double[] Lengths) Run(InferenceSession session, ReadOnlySpan<char> sounds, float[] style, double speed)
    {
        var input = new long[sounds.Length + 2];
        for (var at = 0; at < sounds.Length; at++) input[at + 1] = Numbers[sounds[at]];
        var row = Math.Min(sounds.Length, style.Length / StyleSize - 1);
        using var answer = session.Run(
        [
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(input, [1, input.Length])),
            NamedOnnxValue.CreateFromTensor("style", new DenseTensor<float>(style.AsMemory(row * StyleSize, StyleSize), [1, StyleSize])),
            NamedOnnxValue.CreateFromTensor("speed", new DenseTensor<float>(new[] { (float)speed }, [1]))
        ]);
        var lengths = answer.Single(value => value.Name == "durations");
        return (answer.Single(value => value.Name == "waveform").AsEnumerable<float>().ToArray(),
            lengths.ElementType == TensorElementType.Int64 ? lengths.AsEnumerable<long>().Select(length => (double)length).ToArray() : lengths.AsEnumerable<float>().Select(length => (double)length).ToArray());
    }

    private InferenceSession Opened(string path)
    {
        if (_speaker is { } open && open.Path == path) return open.Session;
        _speaker?.Session.Dispose();
        _speaker = null;
        using var options = new SessionOptions { IntraOpNumThreads = Math.Min(Cores, Environment.ProcessorCount), LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
        var session = new InferenceSession(path, options);
        _speaker = (path, session);
        return session;
    }
}
