using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Vora.Application.Ai;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Books.Reading;
using Vora.Application.Settings;

namespace Vora.Application.Books.Recaps;

public sealed class RecapException(string message) : Exception(message);

public sealed record FinishedRecap(IReadOnlyList<string> Paragraphs, IReadOnlyList<RecapPerson> People);

public interface IRecapWriter
{
    Task<FinishedRecap> WriteAsync(Guid profileId, Guid bookId, string? locator, IProgress<double> progress, CancellationToken cancellationToken = default);
}

public sealed class RecapWriter(IEbookOpener opener, IServiceScopeFactory scopes, IRecapNotes notes, IOptions<StoragePathsOptions> paths) : IRecapWriter
{
    public const string UsageId = "book_recaps";
    public const int LeastRead = 2_000;
    public const string TooEarly = "There isn't enough to look back on yet. Read a little further first.";
    public const string NoAnswer = "The AI didn't give a usable answer. Try again in a moment.";

    private const int Attempts = 2;

    public static string FolderIn(StoragePathsOptions paths) => Path.Combine(StorageRoots.ConvertedBooks(paths), "recaps");

    public async Task<FinishedRecap> WriteAsync(Guid profileId, Guid bookId, string? locator, IProgress<double> progress, CancellationToken cancellationToken = default)
    {
        var opening = await opener.FindReadableFileAsync(bookId, cancellationToken);
        if (opening.FileId is not { } fileId || await opener.OpenAsync(bookId, fileId, cancellationToken) is not { } book) throw new RecapException(opening.WhyNot ?? EbookOpener.FileIsGone);

        var read = await Task.Run(() => Read(book, locator, cancellationToken), cancellationToken);
        if (read.Length < LeastRead) throw new RecapException(TooEarly);

        var folder = FolderIn(paths.Value);
        var fingerprint = await Task.Run(() => BookFingerprint.Of(book.FilePath), cancellationToken);
        var kept = notes.Find(folder, fingerprint);
        var missing = Enumerable.Range(0, read.Whole.Count).Where(part => !kept.ContainsKey(part)).ToList();
        var made = new string[read.Whole.Count];
        foreach (var part in Enumerable.Range(0, made.Length).Except(missing)) made[part] = kept[part];

        var done = 0;
        await Parallel.ForEachAsync(missing, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, await WithAiAsync(ai => ai.GetParallelismAsync())), CancellationToken = cancellationToken }, async (part, token) =>
        {
            made[part] = await AskAsync(RecapPrompts.ForNotes(read.Whole[part]), RecapPrompts.ReadNotes, profileId, token);
            notes.Save(folder, fingerprint, part, made[part]);
            progress.Report(Interlocked.Increment(ref done) / (missing.Count + 1d));
        });

        var earlier = made.Where(text => text.Length > 0).ToList();
        while (earlier.Sum(text => text.Length) > RecapPassages.PartLength && earlier.Count > 1) earlier = await CondenseAsync(earlier, profileId, cancellationToken);

        var written = await AskAsync(RecapPrompts.ForRecap(SoFar(earlier, read.Rest)), RecapPrompts.ReadRecap, profileId, cancellationToken);
        return new FinishedRecap(written.Paragraphs, written.People);
    }

    private static ReadPassages Read(Ebook book, string? locator, CancellationToken cancellationToken)
    {
        var pages = book.Sentences(cancellationToken);
        if (locator is null) return RecapPassages.Before(pages, null);
        return ReadAlongPlaces.SentenceAt(locator, pages) is { } place ? RecapPassages.Before(pages, place) : new ReadPassages([], string.Empty);
    }

    private async Task<List<string>> CondenseAsync(List<string> earlier, Guid profileId, CancellationToken cancellationToken)
    {
        var shorter = new List<string>();
        var group = new StringBuilder();
        for (var index = 0; index < earlier.Count; index++)
        {
            group.Append(earlier[index]).Append("\n\n");
            if (index + 1 < earlier.Count && group.Length + earlier[index + 1].Length <= RecapPassages.PartLength) continue;
            shorter.Add(await AskAsync(RecapPrompts.ForNotes(group.ToString()), RecapPrompts.ReadNotes, profileId, cancellationToken));
            group.Clear();
        }
        return shorter;
    }

    private static string SoFar(IReadOnlyList<string> earlier, string rest)
    {
        var text = new StringBuilder();
        for (var index = 0; index < earlier.Count; index++) text.Append("Notes, part ").Append(index + 1).Append(":\n").Append(earlier[index]).Append("\n\n");
        if (rest.Length > 0) text.Append("The last pages read:\n").Append(rest);
        return text.ToString().Trim();
    }

    private async Task<T> AskAsync<T>(string prompt, Func<string?, T?> read, Guid profileId, CancellationToken cancellationToken) where T : class
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (read(await WithAiAsync(ai => ai.CompleteJsonAsync(UsageId, prompt, cancellationToken, temperature: 0.2, profileId: profileId))) is { } answer) return answer;
        }
        throw new RecapException(NoAnswer);
    }

    private async Task<T> WithAiAsync<T>(Func<IOpenAiClient, Task<T>> ask)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await ask(scope.ServiceProvider.GetRequiredService<IOpenAiClient>());
    }
}
