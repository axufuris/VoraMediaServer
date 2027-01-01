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

public sealed record BookCharacter(string Name, IReadOnlyList<string> AlsoCalled, string About, string? FirstSeen);

public interface IRecapWriter
{
    Task<FinishedRecap> WriteAsync(Guid profileId, Guid bookId, string? locator, IProgress<double> progress, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BookCharacter>> ListCharactersAsync(Guid profileId, Guid bookId, string? locator, IProgress<double> progress, CancellationToken cancellationToken = default);
}

public sealed class RecapWriter(IEbookOpener opener, IServiceScopeFactory scopes, IRecapNotes notes, IOptions<StoragePathsOptions> paths) : IRecapWriter
{
    public const string UsageId = "book_recaps";
    public const int LeastRead = 2_000;
    public const string TooEarly = "There isn't enough to look back on yet. Read a little further first.";
    public const string NoAnswer = "The AI didn't give a usable answer. Try again in a moment.";

    private const int Attempts = 2;
    private const int LongestPeople = 11_000;

    public static string FolderIn(StoragePathsOptions paths) => Path.Combine(StorageRoots.ConvertedBooks(paths), "recaps");

    public async Task<FinishedRecap> WriteAsync(Guid profileId, Guid bookId, string? locator, IProgress<double> progress, CancellationToken cancellationToken = default)
    {
        var read = await LookBackAsync(profileId, bookId, locator, progress, cancellationToken);
        var earlier = read.Notes.Select(RecapPrompts.TextOf).Where(text => text.Length > 0).ToList();
        while (earlier.Sum(text => text.Length) > RecapPassages.PartLength && earlier.Count > 1) earlier = await CondenseAsync(earlier, RecapPrompts.ForNotes, answer => RecapPrompts.ReadNotes(answer) is { } note ? RecapPrompts.TextOf(note) : null, profileId, cancellationToken);

        var written = await AskAsync(RecapPrompts.ForRecap(SoFar(earlier, read.Passages.Rest)), RecapPrompts.ReadRecap, profileId, cancellationToken);
        return new FinishedRecap(written.Paragraphs, read.Names.Keep(written.People, person => person.Name, person => person.About));
    }

    public async Task<IReadOnlyList<BookCharacter>> ListCharactersAsync(Guid profileId, Guid bookId, string? locator, IProgress<double> progress, CancellationToken cancellationToken = default)
    {
        var read = await LookBackAsync(profileId, bookId, locator, progress, cancellationToken);
        var earlier = read.Notes.Select(note => PeopleText(note.People.Select(person => $"{person.Name}: {person.About}"))).Where(text => text.Length > 0).ToList();
        while (earlier.Sum(text => text.Length) > RecapPassages.PartLength && earlier.Count > 1) earlier = await CondenseAsync(earlier, CharacterPrompts.ForList, answer => CharacterPrompts.Read(answer) is { } people ? PeopleText(people.Select(Line)) : null, profileId, cancellationToken);

        var soFar = SoFar(earlier, read.Passages.Rest);
        if (soFar.Length == 0) return [];
        var listed = await AskAsync(CharacterPrompts.ForList(soFar), CharacterPrompts.Read, profileId, cancellationToken);
        return CharacterPlaces.Place(read.Names.Keep(listed, one => one.Name, one => one.About, one => one.AlsoCalled), read.Names, read.Pages, read.Place, read.Contents);
    }

    private async Task<LookedBack> LookBackAsync(Guid profileId, Guid bookId, string? locator, IProgress<double> progress, CancellationToken cancellationToken)
    {
        var opening = await opener.FindReadableFileAsync(bookId, cancellationToken);
        if (opening.FileId is not { } fileId || await opener.OpenAsync(bookId, fileId, cancellationToken) is not { } book) throw new RecapException(opening.WhyNot ?? EbookOpener.FileIsGone);

        var (pages, place, read) = await Task.Run(() => Read(book, locator, cancellationToken), cancellationToken);
        if (read.Length < LeastRead) throw new RecapException(TooEarly);

        var folder = FolderIn(paths.Value);
        var fingerprint = await Task.Run(() => BookFingerprint.Of(book.FilePath), cancellationToken);
        using var turn = await notes.WaitForTurnAsync(fingerprint, cancellationToken);
        var kept = notes.Find(folder, fingerprint);
        var missing = Enumerable.Range(0, read.Whole.Count).Where(part => !kept.ContainsKey(part)).ToList();
        var made = new RecapNote[read.Whole.Count];
        foreach (var part in Enumerable.Range(0, made.Length).Except(missing)) made[part] = kept[part];

        var done = 0;
        await Parallel.ForEachAsync(missing, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, await WithAiAsync(ai => ai.GetParallelismAsync())), CancellationToken = cancellationToken }, async (part, token) =>
        {
            var note = await AskAsync(RecapPrompts.ForNotes(read.Whole[part]), RecapPrompts.ReadNotes, profileId, token);
            made[part] = note with { People = new RecapNames(read.Whole[part]).Keep(note.People, person => person.Name, person => person.About) };
            notes.Save(folder, fingerprint, part, made[part]);
            progress.Report(Interlocked.Increment(ref done) / (missing.Count + 1d));
        });
        return new LookedBack(read, made, new RecapNames(string.Join('\n', read.Whole.Append(read.Rest))), pages, place, book.Manifest.Toc);
    }

    private static (IReadOnlyList<BookPageSentences> Pages, SentencePlace? Place, ReadPassages Passages) Read(Ebook book, string? locator, CancellationToken cancellationToken)
    {
        var pages = book.Sentences(cancellationToken);
        if (locator is null) return (pages, null, RecapPassages.Before(pages, null));
        return ReadAlongPlaces.SentenceAt(locator, pages) is { } place ? (pages, place, RecapPassages.Before(pages, place)) : (pages, null, new ReadPassages([], string.Empty));
    }

    private static string Line(ListedCharacter one) => one.AlsoCalled.Count == 0 ? $"{one.Name}: {one.About}" : $"{one.Name} (also {string.Join(", ", one.AlsoCalled)}): {one.About}";

    private static string PeopleText(IEnumerable<string> lines)
    {
        var text = new StringBuilder();
        foreach (var line in lines)
        {
            if (text.Length + line.Length >= LongestPeople) break;
            text.Append(line).Append('\n');
        }
        return text.ToString().Trim();
    }

    private async Task<List<string>> CondenseAsync(List<string> earlier, Func<string, string> ask, Func<string?, string?> read, Guid profileId, CancellationToken cancellationToken)
    {
        var shorter = new List<string>();
        var group = new StringBuilder();
        for (var index = 0; index < earlier.Count; index++)
        {
            group.Append(earlier[index]).Append("\n\n");
            if (index + 1 < earlier.Count && group.Length + earlier[index + 1].Length <= RecapPassages.PartLength) continue;
            shorter.Add(await AskAsync(ask(group.ToString()), read, profileId, cancellationToken));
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

    private sealed record LookedBack(ReadPassages Passages, IReadOnlyList<RecapNote> Notes, RecapNames Names, IReadOnlyList<BookPageSentences> Pages, SentencePlace? Place, IReadOnlyList<EbookLink> Contents);
}
