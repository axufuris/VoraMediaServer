namespace Vora.Application.Voices;

public sealed record PronouncedWord(int TextStart, int TextLength, int SoundStart, int SoundLength);

public sealed record PronouncedText(string Sounds, IReadOnlyList<PronouncedWord> Words);

public interface IPronouncer
{
    Task<PronouncedText> PronounceAsync(string text, string language, CancellationToken cancellationToken = default);
}

public interface IWordSounder
{
    Task<IReadOnlyDictionary<string, string>> SoundOutAsync(IReadOnlyCollection<string> words, string language, CancellationToken cancellationToken = default);
}
