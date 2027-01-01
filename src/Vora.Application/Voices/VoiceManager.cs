using Vora.Application.Streaming;

namespace Vora.Application.Voices;

public sealed record SpokenWord(int Start, int Length, double From, double To);

public sealed record SpokenClip(double Seconds, IReadOnlyList<SpokenWord> Words);

public sealed record SpokenTextVM(string Url, double Seconds, IReadOnlyList<SpokenWord> Words, DateTime ExpiresAt);

public sealed record VoiceVM(string Id, string Name, string Language);

public sealed record VoicesVM(bool AreReady, string DefaultVoice, IReadOnlyList<VoiceVM> Voices, VoiceChoices InUse);

public enum SpeechProblem
{
    NotReady,
    UnknownVoice,
    NothingToSay,
    TooLong,
    BadSpeed,
    Busy
}

public sealed record SpeechAnswer(SpokenTextVM? Spoken, SpeechProblem? Problem);

public interface IVoiceManager
{
    VoicesVM List(bool isAllowed, VoiceChoices inUse);
    Task<SpeechAnswer> SpeakAsync(string? text, string? voiceId, double speed, CancellationToken cancellationToken = default);
    string? FindClip(string token);
}

public sealed class VoiceManager(IVoiceFiles files, ISpeechEngine engine, IPronouncer pronouncer, IVoiceEncoder encoder, VoiceClipCache clips, IStreamingTokenSigner signer) : IVoiceManager, IDisposable
{
    public const int LongestText = 2000;
    public const int MostWaiting = 8;
    public const double SlowestSpeed = 0.5;
    public const double FastestSpeed = 2;

    private const string Scope = "voice";
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(24);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private int _waiting;

    public VoicesVM List(bool isAllowed, VoiceChoices inUse) => new(isAllowed && files.AreReady, VoiceCatalog.DefaultId, VoiceCatalog.All.Select(voice => new VoiceVM(voice.Id, voice.Name, voice.Language)).ToList(), inUse);

    public async Task<SpeechAnswer> SpeakAsync(string? text, string? voiceId, double speed, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return new SpeechAnswer(null, SpeechProblem.NothingToSay);
        if (text.Length > LongestText) return new SpeechAnswer(null, SpeechProblem.TooLong);
        if (speed is not (>= SlowestSpeed and <= FastestSpeed)) return new SpeechAnswer(null, SpeechProblem.BadSpeed);
        if (VoiceCatalog.Find(voiceId ?? VoiceCatalog.DefaultId) is not { } voice) return new SpeechAnswer(null, SpeechProblem.UnknownVoice);
        if (!files.AreReady) return new SpeechAnswer(null, SpeechProblem.NotReady);

        var name = VoiceClipCache.NameOf(text, voice.Id, speed);
        if (clips.Find(name) is { } kept) return Answer(name, kept);

        try
        {
            if (Interlocked.Increment(ref _waiting) > MostWaiting) return new SpeechAnswer(null, SpeechProblem.Busy);
            await _turn.WaitAsync(cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref _waiting);
        }

        try
        {
            if (clips.Find(name) is { } justMade) return Answer(name, justMade);
            var (samples, words) = await SayAsync(text, voice, speed, cancellationToken);
            if (samples.Length == 0) return new SpeechAnswer(null, SpeechProblem.NothingToSay);
            var clip = new SpokenClip(Math.Round((double)samples.Length / SpokenSounds.SamplesPerSecond, 3), words);
            clips.Add(name, clip, await encoder.ToMp3Async(samples, SpokenSounds.SamplesPerSecond, cancellationToken));
            return Answer(name, clip);
        }
        finally
        {
            _turn.Release();
        }
    }

    public string? FindClip(string token) => signer.TryVerify(token, Scope, out var name) && name.Length == 32 && name.All(char.IsAsciiHexDigitLower) ? clips.FindSound(name) : null;

    public void Dispose() => _turn.Dispose();

    private SpeechAnswer Answer(string name, SpokenClip clip) =>
        new(new SpokenTextVM($"/api/voices/clips/{signer.Sign(Scope, name, Ttl)}", clip.Seconds, clip.Words, DateTime.UtcNow.Add(Ttl)), null);

    private async Task<(float[] Samples, List<SpokenWord> Words)> SayAsync(string text, Voice voice, double speed, CancellationToken cancellationToken)
    {
        var said = await files.GetAsync(voice, cancellationToken);
        var samples = new List<float>();
        var words = new List<SpokenWord>();
        foreach (var (start, part) in SpokenParts.Of(text))
        {
            var pronounced = await pronouncer.PronounceAsync(part, voice.Language, cancellationToken);
            if (pronounced.Words.Count == 0) continue;
            var sounds = new string(pronounced.Sounds.Select(sound => engine.CanSay(sound) ? sound : ' ').ToArray());
            var spoken = await engine.SpeakAsync(sounds, speed, said, cancellationToken);
            var before = (double)samples.Count / SpokenSounds.SamplesPerSecond;
            words.AddRange(pronounced.Words.Select(word => new SpokenWord(
                start + word.TextStart, word.TextLength,
                Math.Round(before + spoken.SoundStarts[word.SoundStart], 3),
                Math.Round(before + spoken.SoundStarts[word.SoundStart + word.SoundLength], 3))));
            samples.AddRange(spoken.Samples);
        }
        return (samples.ToArray(), words);
    }
}
