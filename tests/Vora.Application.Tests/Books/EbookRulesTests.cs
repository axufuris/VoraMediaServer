using Vora.Application.Books;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Books;

public class EbookRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(0.0005, false, false, true)]
    [InlineData(0.002, false, false, false)]
    [InlineData(0, true, false, false)]
    [InlineData(0.01, true, true, true)]
    [InlineData(0.03, true, true, false)]
    public void A_peek_saves_nothing(double progress, bool hasPlace, bool isFinished, bool savesNothing) =>
        EbookRules.SavesNothing(progress, hasPlace, isFinished).Should().Be(savesNothing);

    [Theory]
    [InlineData("""{"href":"a.xhtml"}""", true)]
    [InlineData("[]", false)]
    [InlineData("half", false)]
    [InlineData(" ", false)]
    [InlineData(null, false)]
    public void Only_a_json_object_is_a_place(string? locator, bool expected) => EbookRules.IsLocator(locator).Should().Be(expected);

    [Fact]
    public void A_place_that_is_too_long_is_refused() =>
        EbookRules.IsLocator($$"""{"href":"{{new string('a', EbookRules.LongestLocator)}}"}""").Should().BeFalse();

    [Fact]
    public void A_late_save_counts_from_when_it_was_read()
    {
        EbookRules.ReadAt(90, Now).Should().Be(Now.AddSeconds(-90));
        EbookRules.ReadAt(-5, Now).Should().Be(Now);
        EbookRules.ReadAt(double.NaN, Now).Should().Be(Now);
        EbookRules.ReadAt(double.MaxValue, Now).Should().Be(Now);
        EbookRules.ReadAt(null, Now).Should().Be(Now);
    }

    [Theory]
    [InlineData(AnnotationKind.Bookmark, "{}", null, null, true)]
    [InlineData(AnnotationKind.Highlight, "{}", "marked", "Blue", true)]
    [InlineData(AnnotationKind.Highlight, "{}", " ", null, false)]
    [InlineData(AnnotationKind.Note, null, "marked", null, false)]
    [InlineData(AnnotationKind.Note, "{}", null, "url(x)", false)]
    [InlineData((AnnotationKind)0, "{}", null, null, false)]
    public void Annotations_are_checked(AnnotationKind kind, string? locator, string? quote, string? color, bool accepted) =>
        (AnnotationManager.ProblemWith(new NewAnnotation(kind, locator, quote, null, color)) == null).Should().Be(accepted);
}
