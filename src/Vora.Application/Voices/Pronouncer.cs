namespace Vora.Application.Voices;

public sealed class Pronouncer(IWordSounder sounder) : IPronouncer
{
    private readonly Lazy<EnglishWords> _american = new(() => Open(isBritish: false));
    private readonly Lazy<EnglishWords> _british = new(() => Open(isBritish: true));

    public Task<PronouncedText> PronounceAsync(string text, string language, CancellationToken cancellationToken = default) =>
        new EnglishPronouncer(language == VoiceCatalog.British ? _british.Value : _american.Value, sounder, language).PronounceAsync(text, cancellationToken);

    private static EnglishWords Open(bool isBritish)
    {
        var region = isBritish ? "gb" : "us";
        using var gold = Read($"{region}_gold");
        using var silver = Read($"{region}_silver");
        return new EnglishWords(isBritish, gold, silver);
    }

    private static Stream Read(string name) =>
        new System.IO.Compression.GZipStream(
            typeof(Pronouncer).Assembly.GetManifestResourceStream($"Vora.Application.Voices.Words.{name}.json.gz") ?? throw new InvalidOperationException($"The word list {name} is missing."),
            System.IO.Compression.CompressionMode.Decompress);
}
