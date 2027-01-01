using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Vora.Application.Ai;
using Vora.Application.Books.Reading;
using Vora.Application.Books.Recaps;
using Vora.Application.Settings;
using Vora.Application.Tests.Books.Files.Epub;

namespace Vora.Application.Tests.Books.Recaps;

public sealed class RecapWriterTests : IDisposable
{
    private const int Sentences = 1000;
    private const string Notes = """{"happens":"The keeper lit the lamp.","people":[{"name":"Mara","about":"Keeps the light."}]}""";
    private const string Recap = """{"recap":["The lamp is lit."],"people":[{"name":"Mara","about":"Keeps the light."},{"name":"Tobin","about":"Comes later."},{"name":"","about":"x"}]}""";
    private const string Characters = """{"characters":[{"name":"Mara","also":["the keeper","Lady Tobin"],"about":"Keeps the light."},{"name":"Tobin","about":"Drowns the light."},{"name":"Mara's brother","about":"Is Tobin."},{"name":"Voldemar","about":"Knows Mara."},{"name":"the narrator","about":"Tells it."}]}""";

    private readonly string _folder = Directory.CreateTempSubdirectory("vora-recap-").FullName;
    private readonly IEbookOpener _opener = Substitute.For<IEbookOpener>();
    private readonly Ai _ai = new();
    private readonly RecapNotes _notes = new();
    private readonly Guid _book = Guid.NewGuid();
    private readonly Guid _profile = Guid.NewGuid();
    private readonly StoragePathsOptions _paths;

    public RecapWriterTests()
    {
        _paths = new StoragePathsOptions { ConvertedBooks = Path.Combine(_folder, "converted") };
        var path = Path.Combine(_folder, "book.epub");
        File.WriteAllBytes(path, new EpubBuilder().Build());
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            zip.GetEntry("OPS/text/one.xhtml")!.Delete();
            using var page = zip.CreateEntry("OPS/text/one.xhtml").Open();
            page.Write(EpubBuilder.Page(string.Concat(Enumerable.Range(0, Sentences).Select(number => $"<p>{Sentence(number)}</p>"))));
        }
        var file = Guid.NewGuid();
        _opener.FindReadableFileAsync(_book, Arg.Any<CancellationToken>()).Returns(new EbookOpening(file, null));
        _opener.OpenAsync(_book, file, Arg.Any<CancellationToken>()).Returns(Ebook.Open(path));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Sentence(int number) => $"Sentence number {number:0000} is about the lamp, the harbour and {(number < 500 ? "Mara" : "Tobin")}.";

    private static string At(int number) => JsonSerializer.Serialize(new { href = "content/OPS/text/one.xhtml", locations = new { progression = number / (double)Sentences }, text = new { highlight = Sentence(number) } });

    private RecapWriter Writer()
    {
        var services = new ServiceCollection().AddScoped<IOpenAiClient>(_ => _ai).BuildServiceProvider();
        return new RecapWriter(_opener, services.GetRequiredService<IServiceScopeFactory>(), _notes, Options.Create(_paths));
    }

    private Task<FinishedRecap> Write(string? locator) => Writer().WriteAsync(_profile, _book, locator, new Progress<double>(), TestContext.Current.CancellationToken);

    private Task<IReadOnlyList<BookCharacter>> List(string? locator) => Writer().ListCharactersAsync(_profile, _book, locator, new Progress<double>(), TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(100)]
    [InlineData(437)]
    [InlineData(999)]
    public async Task Nothing_from_the_open_page_on_is_sent(int reading)
    {
        var recap = await Write(At(reading));

        var sent = string.Join('\n', _ai.Asked);
        foreach (var number in Enumerable.Range(0, reading)) sent.Should().Contain(Sentence(number));
        foreach (var number in Enumerable.Range(reading, Sentences - reading)) sent.Should().NotContain(Sentence(number));
        recap.Paragraphs.Should().Equal("The lamp is lit.");
        recap.People[0].Should().Be(new RecapPerson("Mara", "Keeps the light."));
    }

    [Fact]
    public async Task Only_pages_read_since_are_sent_the_next_time()
    {
        await Write(At(700));
        _ai.Asked.Clear();

        await Write(At(720));

        _ai.Asked.Should().ContainSingle().Which.Should().Contain("The keeper lit the lamp.").And.Contain(Sentence(719)).And.NotContain(Sentence(10));
    }

    [Fact]
    public async Task Notes_from_a_reader_further_on_are_not_used_for_one_behind()
    {
        _ai.NotesFor = prompt => prompt.Contains(Sentence(600), StringComparison.Ordinal) ? """{"happens":"The keeper drowned."}""" : Notes;
        await Write(null);
        _ai.Asked.Clear();

        await Write(At(400));

        _ai.Asked.Should().ContainSingle().Which.Should().NotContain("drowned");
    }

    [Fact]
    public async Task A_finished_book_is_read_to_the_end()
    {
        await Write(null);

        string.Join('\n', _ai.Asked).Should().Contain(Sentence(Sentences - 1));
    }

    [Fact]
    public async Task Too_few_pages_or_an_unknown_place_ask_nothing()
    {
        await FluentActions.Awaiting(() => Write(At(3))).Should().ThrowAsync<RecapException>().WithMessage(RecapWriter.TooEarly);
        await FluentActions.Awaiting(() => Write("""{"href":"content/OPS/other.xhtml"}""")).Should().ThrowAsync<RecapException>();

        _ai.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task An_answer_that_makes_no_sense_is_asked_for_once_more()
    {
        _ai.NotesFor = _ => "I can't do that.";

        await FluentActions.Awaiting(() => Write(At(700))).Should().ThrowAsync<RecapException>().WithMessage(RecapWriter.NoAnswer);

        _ai.Asked.Should().HaveCountGreaterThanOrEqualTo(2);
    }

    [Fact]
    public async Task Notes_too_long_for_one_request_are_condensed_first()
    {
        _ai.NotesFor = prompt => prompt.Contains("Sentence number", StringComparison.Ordinal) ? JsonSerializer.Serialize(new { happens = new string('x', 3_900) }) : Notes;
        var kept = new RecapNotes();
        var folder = RecapWriter.FolderIn(_paths);
        var print = Vora.Application.Books.ReadAlong.BookFingerprint.Of(Path.Combine(_folder, "book.epub"));
        await Write(null);

        kept.Find(folder, print).Should().HaveCount(2);
        _ai.Asked.Should().OnlyContain(prompt => prompt.Length < RecapPassages.PartLength + 12_000);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(700)]
    public async Task The_character_list_is_made_from_the_pages_read_only(int reading)
    {
        var list = await List(At(reading));

        var sent = string.Join('\n', _ai.Asked);
        sent.Should().Contain(Sentence(reading - 1));
        foreach (var number in Enumerable.Range(reading, Sentences - reading)) sent.Should().NotContain(Sentence(number));
        list.Should().ContainSingle(one => one.Name == "Mara").Which.Should().BeEquivalentTo(new BookCharacter("Mara", ["the keeper"], "Keeps the light.", null));
    }

    [Fact]
    public async Task Someone_who_has_not_appeared_yet_is_dropped_however_the_ai_knows_them()
    {
        (await List(At(300))).Select(one => one.Name).Should().Equal("Mara", "the narrator");
        (await List(At(700))).Select(one => one.Name).Should().Equal("Mara", "Tobin", "Mara's brother", "the narrator");
        (await Write(At(300))).People.Select(person => person.Name).Should().Equal("Mara");
    }

    [Fact]
    public async Task The_recap_and_the_list_share_their_notes()
    {
        await Write(At(700));
        _ai.Asked.Clear();

        await List(At(700));
        await Task.WhenAll(List(null), Write(null));

        _ai.Asked.Count(prompt => prompt.StartsWith("Take short notes", StringComparison.Ordinal)).Should().Be(1);
    }

    [Fact]
    public async Task More_people_than_fit_one_request_are_joined_in_steps()
    {
        _ai.NotesFor = prompt => JsonSerializer.Serialize(new { happens = "", people = Enumerable.Range(0, 40).Select(number => new { name = "Mara", about = new string('x', 390) }) });
        _ai.List = _ => JsonSerializer.Serialize(new { characters = Enumerable.Range(0, 60).Select(number => new { name = "Mara" + new string(' ', number) + ".", about = new string('y', 390) }) });
        var folder = RecapWriter.FolderIn(_paths);
        var print = Vora.Application.Books.ReadAlong.BookFingerprint.Of(Path.Combine(_folder, "book.epub"));
        await Write(null);
        var note = _notes.Find(folder, print)[0];
        note.People.Should().HaveCount(40);

        await List(null);

        _ai.Asked.Should().OnlyContain(prompt => prompt.Length < 2 * RecapPassages.PartLength + 12_000);
    }

    private sealed class Ai : IOpenAiClient
    {
        public ConcurrentBag<string> Asked { get; } = [];
        public Func<string, string> NotesFor { get; set; } = _ => Notes;
        public Func<string, string> List { get; set; } = _ => Characters;

        public Task<bool> IsConfiguredAsync() => Task.FromResult(true);
        public Task<string?> GetEmbeddingModelAsync() => Task.FromResult<string?>(null);
        public Task<int> GetParallelismAsync() => Task.FromResult(3);
        public Task<IReadOnlyList<float[]?>?> EmbedAsync(string pluginId, IReadOnlyList<string> inputs, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<float[]?>?>(null);

        public Task<string?> CompleteJsonAsync(string pluginId, string prompt, CancellationToken cancellationToken = default, double? temperature = null, string? modelSettingKey = null, Guid? profileId = null)
        {
            Asked.Add(prompt);
            return Task.FromResult<string?>(prompt.StartsWith("Take short notes", StringComparison.Ordinal) ? NotesFor(prompt) : prompt.StartsWith("List the characters", StringComparison.Ordinal) ? List(prompt) : Recap);
        }
    }
}
