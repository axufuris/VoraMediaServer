using Vora.Application.Books.ReadAlong;

namespace Vora.Application.Tests.Books.ReadAlong;

public class SentenceTimerTests
{
    private static readonly string[] Story =
    [
        "The harbour lamp was lit an hour early.", "Nobody could say who had done it.", "Mara counted the boats twice.",
        "One more was there than before.", "The old keeper laughed.", "He did not put the lantern down."
    ];

    private static IReadOnlyList<BookPageSentences> Book(params string[][] pages) =>
        pages.Select((page, number) => new BookPageSentences($"content/{number}.xhtml", page.Select((text, index) => new PageSentence($"vora-s{index}", text)).ToList())).ToList();

    private static List<SpokenWord> Speak(IEnumerable<string> sentences, double start = 0)
    {
        var at = start;
        var words = new List<SpokenWord>();
        foreach (var sentence in sentences)
        {
            foreach (var word in SpokenText.Words(sentence))
            {
                words.Add(new SpokenWord(word.Key, at, at + 0.3));
                at += 0.4;
            }
            at += 0.6;
        }
        return words;
    }

    [Fact]
    public void Times_every_sentence_across_pages()
    {
        var spoken = Speak(Story);
        var timed = SentenceTimer.Time(Book(Story[..3], Story[3..]), spoken, TestContext.Current.CancellationToken);

        timed.Sentences.Should().HaveCount(6);
        timed.Sentences[0].Begin.Should().Be(0);
        timed.Sentences[3].Should().Match<TimedSentence>(sentence => sentence.Page == 1 && sentence.Id == "vora-s0");
        timed.Sentences[3].Begin.Should().BeApproximately(spoken.First(word => word.Key == "more").Begin - 0.4, 0.001);
        timed.TextCovered.Should().Be(1);
        timed.AudioCovered.Should().Be(1);
    }

    [Fact]
    public void Skips_what_only_the_book_or_only_the_audio_has()
    {
        string[] front = ["Copyright by the harbour press, all rights reserved."];
        string[] intro = ["This recording is in the public domain and read by a volunteer."];
        var timed = SentenceTimer.Time(Book(front, Story), Speak([.. intro, .. Story]), TestContext.Current.CancellationToken);

        timed.Sentences.Should().HaveCount(6).And.OnlyContain(sentence => sentence.Page == 1);
        timed.TextCovered.Should().BeLessThan(1);
        timed.AudioCovered.Should().BeLessThan(1);
    }

    [Fact]
    public void Lives_with_words_heard_wrongly()
    {
        var heard = Story.ToArray();
        heard[0] = "The harbor lamb was lit an our early.";
        heard[2] = "Tomorrow county vote spies.";
        var timed = SentenceTimer.Time(Book(Story), Speak(heard), TestContext.Current.CancellationToken);

        timed.Sentences.Should().HaveCount(6);
        timed.Sentences[2].Begin.Should().BeGreaterThanOrEqualTo(timed.Sentences[1].End);
        timed.Sentences[2].End.Should().BeLessThanOrEqualTo(timed.Sentences[3].Begin);
    }

    [Fact]
    public void Leaves_a_cut_part_untimed()
    {
        var timed = SentenceTimer.Time(Book(Story), Speak([Story[0], Story[1], Story[4], Story[5]]), TestContext.Current.CancellationToken);

        timed.Sentences.Select(sentence => sentence.Id).Should().Equal("vora-s0", "vora-s1", "vora-s4", "vora-s5");
    }

    [Fact]
    public void Times_nothing_for_another_book()
    {
        string[] other = ["Quantum engines hum beneath glass mountains.", "Seven copper birds argue about geometry."];
        SentenceTimer.Time(Book(Story), Speak(other), TestContext.Current.CancellationToken).TextCovered.Should().Be(0);
        SentenceTimer.Time(Book(Story), [], TestContext.Current.CancellationToken).Sentences.Should().BeEmpty();
        SentenceTimer.Time([], Speak(Story), TestContext.Current.CancellationToken).Sentences.Should().BeEmpty();
    }

    [Fact]
    public void Times_never_go_back_in_a_long_noisy_book()
    {
        var random = new Random(7);
        string[] words = Enumerable.Range(0, 900).Select(number => $"w{(char)('a' + number % 26)}{number * 7919 % 1000:x}").ToArray();
        var sentences = Enumerable.Range(0, 4000).Select(_ => string.Join(' ', Enumerable.Range(0, random.Next(3, 18)).Select(_ => words[random.Next(words.Length)])) + ".").ToArray();
        var spoken = Speak(sentences).Where(_ => random.NextDouble() > 0.08).Select(word => random.NextDouble() < 0.08 ? word with { Key = "noise" } : word).ToList();

        var timed = SentenceTimer.Time(Book(sentences), spoken, TestContext.Current.CancellationToken);

        timed.TextCovered.Should().BeGreaterThan(0.97);
        timed.Sentences.Zip(timed.Sentences.Skip(1)).Should().OnlyContain(pair => pair.Second.Begin >= pair.First.Begin && pair.First.End <= pair.Second.Begin);
    }
}
