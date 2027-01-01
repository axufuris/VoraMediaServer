using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vora.Application.Books.Reading;
using Vora.Application.ModelFiles;

namespace Vora.Application.Books.ReadAlong;

public enum ReadAlongStep
{
    GettingModel = 0,
    Listening = 1,
    Matching = 2
}

public sealed record ReadAlongProgress(ReadAlongStep Step, double Done);

public sealed record ReadAlongRequest(string BookPath, IReadOnlyList<BookFile> Audio, string ConvertedFolder, string ReadAlongFolder, string ModelsFolder, string? Model = null)
{
    public Func<Task>? BeforeListening { get; init; }
}

public interface IReadAlongMaker
{
    Task<ReadAlongMap> MakeAsync(ReadAlongRequest request, IProgress<ReadAlongProgress>? progress = null, CancellationToken cancellationToken = default);
}

public sealed class ReadAlongMaker(IEbookShelf shelf, ISpeechReader speech, IModelFileStore models, IReadAlongStore store, ILogger<ReadAlongMaker> logger) : IReadAlongMaker
{
    public const double PartSeconds = 600;
    public const double OverlapSeconds = 10;
    public const string AudioInMap = "audiobook";

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _busy = new(StringComparer.Ordinal);

    public async Task<ReadAlongMap> MakeAsync(ReadAlongRequest request, IProgress<ReadAlongProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        if (request.Audio.Count == 0) throw new ArgumentException("The audiobook has no files.", nameof(request));
        var book = BookFingerprint.Of(request.BookPath);
        var audio = BookFingerprint.Of(request.Audio);

        var gate = _busy.GetOrAdd(audio, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (store.Find(request.BookPath, book, audio, request.ReadAlongFolder) is { } kept) return kept;

            var ebook = shelf.Open(request.BookPath, request.ConvertedFolder, cancellationToken);
            var pages = ebook.Sentences(cancellationToken);
            var model = SpeechModels.Find(request.Model);
            var words = await ListenAsync(request, model, audio, LanguageOf(ebook), progress, cancellationToken);

            progress?.Report(new ReadAlongProgress(ReadAlongStep.Matching, 0));
            var timed = SentenceTimer.Time(pages, words, cancellationToken);
            var map = new ReadAlongMap(ReadAlongMap.CurrentVersion, book, audio, model.Id, Math.Round(timed.TextCovered, 4), Math.Round(timed.AudioCovered, 4), Parts(pages, timed));
            store.Save(map, request.ReadAlongFolder);
            progress?.Report(new ReadAlongProgress(ReadAlongStep.Matching, 1));

            if (map.MayBeAnotherEdition)
            {
                logger.LogWarning("Read-along covers {Covered:P0} of {Book}. The audiobook may be a different edition.", map.TextCovered, Path.GetFileName(request.BookPath));
            }
            else
            {
                logger.LogInformation("Read-along covers {Covered:P0} of {Book}.", map.TextCovered, Path.GetFileName(request.BookPath));
            }
            return map;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<List<SpokenWord>> ListenAsync(ReadAlongRequest request, SpeechModel model, string audio, string? language, IProgress<ReadAlongProgress>? progress, CancellationToken cancellationToken)
    {
        var total = request.Audio.Sum(file => file.DurationSeconds);
        var parts = Math.Max(1, (int)Math.Ceiling(total / PartSeconds));
        string? modelPath = null;
        var words = new List<SpokenWord>();
        for (var part = 0; part < parts; part++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new ReadAlongProgress(ReadAlongStep.Listening, (double)part / parts));
            var path = Path.Combine(request.ReadAlongFolder, $"{audio}.{model.Id}.{language ?? "auto"}.{part}.words.json.gz");
            var heard = ReadAlongFiles.Read<SpokenWord[]>(path);
            if (heard is null)
            {
                if (request.BeforeListening is { } wait) await wait();
                if (!speech.IsAvailable) throw new SpeechReaderException("This server has no whisper.cpp, so it can't listen to audiobooks.");
                modelPath ??= await models.GetAsync(
                    model,
                    request.ModelsFolder,
                    new Relay(done => progress?.Report(new ReadAlongProgress(ReadAlongStep.GettingModel, done))),
                    cancellationToken);
                var start = part * PartSeconds;
                heard = [.. await speech.ReadAsync(new SpeechRequest(request.Audio, start, Math.Min(PartSeconds + OverlapSeconds, total - start), modelPath, model, language), cancellationToken)];
                ReadAlongFiles.Write(path, heard);
            }
            Join(words, heard, part * PartSeconds);
        }
        progress?.Report(new ReadAlongProgress(ReadAlongStep.Listening, 1));
        return words;
    }

    internal static void Join(List<SpokenWord> words, IReadOnlyList<SpokenWord> next, double start)
    {
        var cut = words.Count == 0 ? start : start + OverlapSeconds / 2;
        words.RemoveAll(word => word.Begin >= cut);
        var latest = words.Count == 0 ? 0 : words[^1].Begin;
        words.AddRange(next.Where(word => word.Begin >= cut && word.Begin >= latest));
    }

    private static List<EbookNarrationPart> Parts(IReadOnlyList<BookPageSentences> pages, TimedBook timed) =>
        timed.Sentences
            .GroupBy(sentence => sentence.Page)
            .Select(page => new EbookNarrationPart(
                pages[page.Key].Href,
                AudioInMap,
                page.Select(sentence => new EbookNarrationItem(sentence.Id, Math.Round(sentence.Begin, 2), Math.Round(sentence.End, 2))).ToList()))
            .ToList();

    private static string? LanguageOf(Ebook ebook) =>
        ebook.Manifest.Metadata.Languages?.FirstOrDefault()?.Split('-', '_')[0].Trim().ToLowerInvariant() is { Length: 2 } language && language.All(char.IsAsciiLetterLower) ? language : null;

    private sealed class Relay(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
