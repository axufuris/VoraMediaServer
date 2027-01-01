using Vora.Application.Voices;

namespace Vora.Application.Tests.Voices;

public class EnglishPronouncerTests
{
    private readonly IWordSounder _sounder = Substitute.For<IWordSounder>();
    private readonly Pronouncer _pronouncer;

    public EnglishPronouncerTests()
    {
        _sounder.SoundOutAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string>());
        _pronouncer = new Pronouncer(_sounder);
    }

    private async Task<string> SoundsOf(string text, string language = VoiceCatalog.American) => (await _pronouncer.PronounceAsync(text, language)).Sounds;

    [Theory]
    [InlineData("Close the door!", "klˈOz ðə dˈɔɹ!")]
    [InlineData("They were close.", "ðA wɜɹ klˈOs.")]
    [InlineData("I've read the letter, but I won't read it again.", "ˌIv ɹˈɛd ðə lˈɛTəɹ, bˌʌt ˌI wOnt ɹˈid ɪt əɡˈɛn.")]
    [InlineData("the edge", "ði ˈɛʤ")]
    [InlineData("We used to live here.", "wi jˈust tə lˈɪv hˈɪɹ.")]
    [InlineData("WHAT THE--?!", "wˌʌt ðə?")]
    [InlineData("\"Bell,\" she said.", "“bˈɛl,” ʃi sˈɛd.")]
    public async Task SaysWordsTheWayTheirPlaceAsksFor(string text, string expected) => (await SoundsOf(text)).Should().Be(expected);

    [Theory]
    [InlineData("gettin'", "getting")]
    [InlineData("HARBOR", "harbor")]
    [InlineData("NOOOO", "no")]
    [InlineData("1024", "ten twenty four")]
    [InlineData("99%", "ninety nine percent")]
    [InlineData("St. Monica", "saint Monica")]
    [InlineData("Mill St", "mill street")]
    public async Task ReadsComicSpellingLikeTheWordItMeans(string written, string meant)
    {
        var sounds = await SoundsOf(written + ".");

        sounds.Should().Be((await SoundsOf(meant + ".")).Replace(written.EndsWith('\'') ? "ɪŋ" : "¤", "ɪn"));
    }

    [Fact]
    public async Task SpellsInitialsOut()
    {
        (await SoundsOf("The FBI called.")).Should().StartWith("ði ˌɛfbˌiˈI");
    }

    [Fact]
    public async Task AsksForWordsItDoesNotKnowAndGuessesWhenNobodyAnswers()
    {
        _sounder.SoundOutAsync(Arg.Is<IReadOnlyCollection<string>>(words => words.Contains("zarkov")), VoiceCatalog.American, Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["zarkov"] = "zˈɑɹkɑv" });

        (await SoundsOf("Zarkov and Blimfok.")).Should().Be("zˈɑɹkɑv ænd blˈɪmfɑk.");
    }

    [Fact]
    public async Task SaysWhereEveryWordIsInTheTextAndInTheSounds()
    {
        const string Text = "On the 21st, Hale paid $3.50.";

        var said = await _pronouncer.PronounceAsync(Text, VoiceCatalog.American, TestContext.Current.CancellationToken);

        said.Words.Select(word => Text.Substring(word.TextStart, word.TextLength)).Should().Equal("On", "the", "21st", "Hale", "paid", "$3.50");
        said.Sounds.Substring(said.Words[2].SoundStart, said.Words[2].SoundLength).Should().Be("twˈɛnti fˈɜɹst");
        said.Words.Should().OnlyContain(word => word.SoundStart + word.SoundLength <= said.Sounds.Length);
    }

    [Fact]
    public async Task SpeaksBritishEnglishToo() => (await SoundsOf("No harbour.", VoiceCatalog.British)).Should().NotBe(await SoundsOf("No harbour."));

    [Theory]
    [InlineData("")]
    [InlineData("...!?")]
    [InlineData("ОН 名前 🎵")]
    public async Task CopesWithTextItCannotRead(string text) => (await _pronouncer.PronounceAsync(text, VoiceCatalog.American, TestContext.Current.CancellationToken)).Should().NotBeNull();

    [Theory]
    [InlineData("0", "zero")]
    [InlineData("1987", "nineteen eighty seven")]
    [InlineData("1905", "nineteen oh five")]
    [InlineData("2000", "two thousand")]
    [InlineData("2,500", "two thousand five hundred")]
    [InlineData("1990s", "nineteen nineties")]
    [InlineData("12th", "twelfth")]
    [InlineData("20th", "twentieth")]
    [InlineData("3.14", "three point one four")]
    [InlineData("$1", "one dollar")]
    [InlineData("£3.01", "three pounds and one penny")]
    [InlineData("007", "zero zero seven")]
    [InlineData("99999999999999999999", "nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine")]
    public void SaysNumbers(string written, string said) => NumberWords.Say(written).Should().Be(said);

    [Theory]
    [InlineData("zˈɑː^ɹkɑːv", "zˈɑɹkɑv")]
    [InlineData("kɹˈe^ɪvən", "kɹˈAvən")]
    [InlineData("hˈo^ʊm", "hˈOm")]
    public void TurnsEspeakSoundsIntoTheVoicesOwn(string espeak, string expected) => EspeakSounds.ToVoice(espeak, isBritish: false).Should().Be(expected);
}
