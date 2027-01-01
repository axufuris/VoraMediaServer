using System.Text.Json;
using Vora.Application.Books;
using Vora.Application.Books.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Books;

public sealed class AnnotationMarkdownTests
{
    private static BookAnnotationVM At(double? progress, string? chapter, AnnotationKind kind, string? quote = null, string? note = null, string? color = null) => new()
    {
        Kind = kind,
        QuotedText = quote,
        Note = note,
        Color = color,
        Locator = progress == null ? "not json" : JsonSerializer.Serialize(new { href = "a", title = chapter, locations = new { totalProgression = progress } }),
    };

    [Fact]
    public void Notes_follow_the_book_under_its_chapters()
    {
        var text = AnnotationMarkdown.Write("Moby Dick", ["Herman Melville"],
        [
            At(0.5, "Cetology", AnnotationKind.Bookmark),
            At(0.02, "Loomings", AnnotationKind.Note, "Call me Ishmael.", "Who is he?\nAsk *Ann*.", "Yellow"),
            At(0.01, "Loomings", AnnotationKind.Highlight, "Some years ago\nnever mind", color: "Green"),
        ]);

        text.Should().Be("""
            # Moby Dick

            by Herman Melville

            ## Loomings

            > Some years ago
            >
            > never mind

            *Highlight · green · 1%*

            > Call me Ishmael.

            Who is he?  
            Ask *Ann*.

            *Note · 2%*

            ## Cetology

            *Bookmark · 50%*

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void A_place_without_a_chapter_is_never_put_under_another()
    {
        var text = AnnotationMarkdown.Write("A", [], [At(null, null, AnnotationKind.Bookmark), At(0.2, "One", AnnotationKind.Bookmark), At(0.1, null, AnnotationKind.Bookmark)]);

        text.Should().Be("# A\n\n*Bookmark · 10%*\n\n## One\n\n*Bookmark · 20%*\n\n## Other pages\n\n*Bookmark*\n");
    }

    [Theory]
    [InlineData("1. First <b>", "> 1\\. First \\<b\\>")]
    [InlineData("# not a heading", "> \\# not a heading")]
    [InlineData("- he said_so*", "> \\- he said\\_so\\*")]
    [InlineData("3.5 miles - far", "> 3.5 miles - far")]
    public void The_books_own_signs_stay_text(string quote, string line) =>
        AnnotationMarkdown.Write("A", [], [At(0, null, AnnotationKind.Highlight, quote)]).Should().Contain($"\n{line}\n");
}
