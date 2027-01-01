using System.Text;
using Vora.Application.Books.ReadAlong;

namespace Vora.Application.Tests.Books.ReadAlong;

public class SpokenTextTests
{
    [Theory]
    [InlineData("Don’t stop, don't!", "dont stop dont")]
    [InlineData("The rabbit-hole", "the rabbit hole")]
    [InlineData("Café naïve ＡＢＣ", "cafe naive abc")]
    [InlineData("Mr. Two", "mister 2")]
    [InlineData("‘tis the dogs’ bone", "tis the dogs bone")]
    [InlineData("猫がA1", "猫 が a1")]
    [InlineData("… — !", "")]
    public void Reads_words_the_same_way_from_a_book_and_from_speech(string text, string expected)
    {
        string.Join(' ', SpokenText.Words(text).Select(word => word.Key)).Should().Be(expected);
    }

    [Theory]
    [InlineData("harbour", "harbor", true)]
    [InlineData("lamp", "lamb", true)]
    [InlineData("the", "she", false)]
    [InlineData("lantern", "eastern", false)]
    public void Knows_words_that_sound_alike(string one, string other, bool expected)
    {
        WordMatcher.AreAlike(one, other).Should().Be(expected);
    }

    [Fact]
    public void Reads_whispers_words_and_times()
    {
        const string json = """
            {"transcription":[
              {"offsets":{"from":0,"to":2000},"tokens":[
                {"text":"[_BEG_]","offsets":{"from":0,"to":0},"t_dtw":-1},
                {"text":" Rab","offsets":{"from":100,"to":300},"t_dtw":12},
                {"text":"bit","offsets":{"from":300,"to":500},"t_dtw":30},
                {"text":" hole","offsets":{"from":500,"to":900},"t_dtw":-1},
                {"text":".","offsets":{"from":900,"to":1000},"t_dtw":95}]},
              {"offsets":{"from":2000,"to":9000},"tokens":[{"text":" Down","offsets":{"from":400,"to":500},"t_dtw":40}]}]}
            """;

        WhisperOutput.Words(Encoding.UTF8.GetBytes(json), 600).Should().Equal(
            new SpokenWord("rabbit", 600.12, 600.5), new SpokenWord("hole", 600.5, 600.95), new SpokenWord("down", 600.5, 602.5));
    }

    [Fact]
    public void Joins_a_letter_whisper_split_over_two_tokens()
    {
        var cat = "猫"u8.ToArray();
        byte[] json =
        [
            .. """{"transcription":[{"offsets":{"from":0,"to":1000},"tokens":[{"text":" """u8[..^1], .. cat[..2],
            .. "\",\"offsets\":{\"from\":100,\"to\":200}},{\"text\":\""u8, .. cat[2..],
            .. "\",\"offsets\":{\"from\":200,\"to\":300}}]}]}"u8
        ];

        WhisperOutput.Words(json, 0).Should().ContainSingle().Which.Should().Be(new SpokenWord("猫", 0.1, 1));
    }
}
