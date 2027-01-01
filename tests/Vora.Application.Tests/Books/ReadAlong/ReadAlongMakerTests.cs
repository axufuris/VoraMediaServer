using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Books;
using Vora.Application.Books.Reading;
using Vora.Application.Books.ReadAlong;
using Vora.Application.ModelFiles;
using Vora.Application.Tests.Books.Files.Epub;

namespace Vora.Application.Tests.Books.ReadAlong;

public sealed partial class ReadAlongMakerTests : IDisposable
{
    private static readonly string[] Words = "harbour lamp keeper tide anchor gull rope barrel lantern pier storm cabin whistle compass ladder ferry pebble signal cargo mast".Split(' ');

    private readonly string _folder = Directory.CreateTempSubdirectory("vora-maker-").FullName;
    private readonly Listener _listener = new();
    private readonly List<ReadAlongProgress> _progress = [];
    private readonly string[] _sentences;
    private string _bookPath;

    public ReadAlongMakerTests()
    {
        var random = new Random(11);
        _sentences = Enumerable.Range(0, 400).Select(_ => Sentence(random)).ToArray();
        _bookPath = WriteBook("<p>Printed in a small shop by the sea.</p>");
        var at = 0d;
        foreach (var sentence in _sentences)
        {
            foreach (var word in SpokenText.Words(sentence))
            {
                _listener.Spoken.Add(new SpokenWord(word.Key, at, at + 0.3));
                at += 0.4;
            }
        }
        File.WriteAllBytes(AudioPath, [1, 2, 3]);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string AudioPath => Path.Combine(_folder, "audio.mp3");
    private double Length => _listener.Spoken[^1].End + 1;

    private static string Sentence(Random random)
    {
        var words = string.Join(' ', Enumerable.Range(0, random.Next(5, 14)).Select(_ => Words[random.Next(Words.Length)]));
        return $"{char.ToUpperInvariant(words[0])}{words[1..]}.";
    }

    private string WriteBook(string front)
    {
        var builder = new EpubBuilder
        {
            Metadata = """<dc:identifier id="id">urn:x</dc:identifier><dc:title>Tides</dc:title><dc:language>en-GB</dc:language>"""
        };
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.epub");
        File.WriteAllBytes(path, builder.Build());
        using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update))
        {
            zip.GetEntry("OPS/text/one.xhtml")!.Delete();
            using var page = zip.CreateEntry("OPS/text/one.xhtml").Open();
            page.Write(EpubBuilder.Page(front + string.Concat(_sentences.Chunk(4).Select(group => $"<p>{string.Join(' ', group)}</p>"))));
        }
        return path;
    }

    private Task<ReadAlongMap> Make(CancellationToken? cancellationToken = null) =>
        new ReadAlongMaker(new EbookShelf(), _listener, new Models(), new ReadAlongStore(), NullLogger<ReadAlongMaker>.Instance).MakeAsync(
            new ReadAlongRequest(_bookPath, [new BookFile(AudioPath, Length, "mp3")], Path.Combine(_folder, "converted"), Path.Combine(_folder, "kept"), Path.Combine(_folder, "models")),
            new Reporter(_progress),
            cancellationToken ?? TestContext.Current.CancellationToken);

    [Fact]
    public async Task Times_every_spoken_sentence_over_the_joins_between_parts()
    {
        var map = await Make();

        var items = map.Pages.Should().ContainSingle().Which.Items;
        map.Pages[0].Href.Should().Be("content/OPS/text/one.xhtml");
        items.Select(item => item.Fragment).Should().Equal(Enumerable.Range(1, 400).Select(number => $"vora-s{number}"));
        var at = 0d;
        foreach (var (item, sentence) in items.Zip(_sentences))
        {
            item.Begin.Should().BeApproximately(at, 0.02);
            at += SpokenText.Words(sentence).Count * 0.4;
        }
        map.MayBeAnotherEdition.Should().BeFalse();
        _listener.Asked.Should().HaveCountGreaterThan(2).And.OnlyContain(request => request.Language == "en" && request.LengthSeconds <= 610);
        _progress[0].Should().Be(new ReadAlongProgress(ReadAlongStep.Listening, 0));
        _progress[^1].Should().Be(new ReadAlongProgress(ReadAlongStep.Matching, 1));
    }

    [Fact]
    public async Task Names_sentences_that_are_in_the_page_the_reader_gets()
    {
        var map = await Make();
        var page = Encoding.UTF8.GetString(Ebook.Open(_bookPath).ReadWithSentences("OPS/text/one.xhtml", TestContext.Current.CancellationToken)!.Content);

        var spans = Span().Matches(page).ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);
        map.Pages[0].Items.Select(item => spans[item.Fragment]).Should().Equal(_sentences);
    }

    [Fact]
    public void Numbers_the_sentences_for_a_voice_and_gives_their_words()
    {
        _bookPath = WriteBook("<p>A  lamp<br/>by&#173;passed <img src=\"x.png\" alt=\"\"/>nobody<sup>2</sup>.</p>");

        var items = Ebook.Open(_bookPath).SpokenPages(TestContext.Current.CancellationToken).Should().ContainSingle().Which.Items;

        items[0].Should().Be(new SpokenSentence("vora-s0", 0, 1, "A lamp bypassed nobody."));
        items.Skip(1).Select(item => item.Text).Should().Equal(_sentences);
        items.Select(item => (item.Begin, item.End)).Should().Equal(Enumerable.Range(0, 401).Select(number => (number, number + 1)));
    }

    [Fact]
    public async Task Names_sentences_the_document_for_the_tvs_can_find()
    {
        var map = await Make();
        var book = Ebook.Open(_bookPath);
        var document = book.ReadDocumentWithSentences("OPS/text/one.xhtml", TestContext.Current.CancellationToken)!;

        var sentences = document.Blocks.SelectMany(block => block.Sentences ?? []).ToDictionary(sentence => sentence.Id, sentence => string.Concat(sentence.Runs.Select(run => run.Text)).Trim());
        var anchors = document.Anchors!.ToDictionary(anchor => anchor.Id);
        map.Pages[0].Items.Select(item => sentences[anchors[item.Fragment].Sentence!.Value]).Should().Equal(_sentences);
        book.ReadDocument("OPS/text/one.xhtml", TestContext.Current.CancellationToken)!.Blocks.Should().BeEquivalentTo(document.Blocks);
    }

    [Fact]
    public async Task Goes_on_after_a_stop_and_does_not_listen_twice()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        _listener.StopAfter = (2, stop);
        await FluentActions.Awaiting(() => Make(stop.Token)).Should().ThrowAsync<OperationCanceledException>();
        _listener.StopAfter = null;
        await Make();
        var asked = _listener.Asked.Select(request => request.StartSeconds).ToList();
        asked.Should().OnlyHaveUniqueItems().And.BeInAscendingOrder();

        await Make();
        _bookPath = WriteBook("<p>A second printing.</p><p>Bound by hand.</p>");
        var map = await Make();

        _listener.Asked.Should().HaveCount(asked.Count);
        map.Pages[0].Items[0].Fragment.Should().Be("vora-s2");
    }

    [Fact]
    public async Task Says_when_the_audio_is_another_book()
    {
        var random = new Random(5);
        for (var index = 0; index < _listener.Spoken.Count; index++) _listener.Spoken[index] = _listener.Spoken[index] with { Key = $"zq{random.Next(5000)}xv" };

        (await Make()).MayBeAnotherEdition.Should().BeTrue();
    }

    [Fact]
    public async Task Needs_whisper_only_to_listen()
    {
        _listener.IsAvailable = false;
        await FluentActions.Awaiting(() => Make()).Should().ThrowAsync<SpeechReaderException>();
        _listener.IsAvailable = true;
        await Make();
        _listener.IsAvailable = false;
        (await Make()).TextCovered.Should().BeGreaterThan(0.9);
    }

    [GeneratedRegex("""<span id="(vora-s\d+)">([^<]*)</span>""")]
    private static partial Regex Span();

    private sealed class Reporter(List<ReadAlongProgress> progress) : IProgress<ReadAlongProgress>
    {
        public void Report(ReadAlongProgress value) => progress.Add(value);
    }

    private sealed class Models : IModelFileStore
    {
        public bool IsReady(ModelFile model, string folder) => true;
        public bool Remove(ModelFile model, string folder) => false;

        public Task<string> GetAsync(ModelFile model, string folder, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(Path.Combine(folder, model.FileName));
    }

    private sealed class Listener : ISpeechReader
    {
        public List<SpokenWord> Spoken { get; } = [];
        public List<SpeechRequest> Asked { get; } = [];
        public (int Parts, CancellationTokenSource Stop)? StopAfter { get; set; }
        public bool IsAvailable { get; set; } = true;

        public Task<IReadOnlyList<SpokenWord>> ReadAsync(SpeechRequest request, CancellationToken cancellationToken = default)
        {
            Asked.Add(request);
            if (StopAfter is { } stop && Asked.Count == stop.Parts) stop.Stop.Cancel();
            return Task.FromResult<IReadOnlyList<SpokenWord>>(Spoken.Where(word => word.Begin >= request.StartSeconds && word.Begin < request.StartSeconds + request.LengthSeconds).ToList());
        }
    }
}
