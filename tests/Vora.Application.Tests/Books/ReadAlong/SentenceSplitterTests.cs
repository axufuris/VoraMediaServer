using Vora.Application.Books.Reading.Documents;

namespace Vora.Application.Tests.Books.ReadAlong;

public class SentenceSplitterTests
{
    private static List<string> Split(string text) => SentenceSplitter.Split(text).Select(part => text[part.Start..part.End]).ToList();

    [Theory]
    [InlineData("It rained. She left.", "It rained.|She left.")]
    [InlineData("“Stop!” he said. “Why?”", "“Stop!” he said.|“Why?”")]
    [InlineData("Mr. Hale met Dr. J. K. Moss at No. 9. They sat.", "Mr. Hale met Dr. J. K. Moss at No. 9.|They sat.")]
    [InlineData("It was I. Nobody else.", "It was I.|Nobody else.")]
    [InlineData("Wait... what? Yes.", "Wait... what?|Yes.")]
    [InlineData("It cost 3.50 then. Now 4.", "It cost 3.50 then.|Now 4.")]
    [InlineData("  CHAPTER I.\nDown the Well  ", "CHAPTER I.|Down the Well")]
    [InlineData("雨が降った。彼は「帰ろう。」と言った。", "雨が降った。|彼は「帰ろう。」|と言った。")]
    [InlineData("هل جاء؟ نعم.", "هل جاء؟|نعم.")]
    [InlineData("No stop at all", "No stop at all")]
    [InlineData("The end.\uFFFC Next one.", "The end.\uFFFC|Next one.")]
    public void Splits_where_a_reader_would_pause(string text, string expected)
    {
        Split(text).Should().Equal(expected.Split('|'));
    }

    [Fact]
    public void Splits_a_very_long_sentence_at_its_pauses()
    {
        var clause = "the boats went out one by one into the fog with their lamps lit and their bells quiet";
        var parts = Split($"{clause}, {clause}; {clause}, {clause}.");

        parts.Should().HaveCount(2);
        parts[0].Should().EndWith(";");
    }

    [Fact]
    public void Leaves_a_long_sentence_without_pauses_whole()
    {
        Split(string.Join(' ', Enumerable.Repeat("word", 100)) + ".").Should().ContainSingle();
    }
}
