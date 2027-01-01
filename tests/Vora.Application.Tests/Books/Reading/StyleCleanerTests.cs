using Vora.Application.Books.Reading;

namespace Vora.Application.Tests.Books.Reading;

public class StyleCleanerTests
{
    private static string Clean(string css) =>
        StyleCleaner.Clean(css, address => EbookAddresses.IsOutside(address) || address.StartsWith('/') ? null : "ok/" + address);

    [Theory]
    [InlineData("p { color: red; margin: 0 1em }", "p { color: red; margin: 0 1em }")]
    [InlineData("p::before { content: '\\201C' }", "p::before { content: \"\u201C\" }")]
    [InlineData("a { background: url( 'a b.png' ) no-repeat }", "a { background: url(\"ok/a b.png\") no-repeat }")]
    [InlineData("a{background:url(a\\ b.png)}", "a{background:url(\"ok/a b.png\")}")]
    [InlineData("@import 'more.css' screen;", "@import \"ok/more.css\" screen;")]
    [InlineData("@namespace url(http://www.w3.org/1999/xhtml);", "@namespace url(\"http://www.w3.org/1999/xhtml\");")]
    [InlineData(".a > .b:not(.c) { content: 'https://printed.example' }", ".a > .b:not(.c) { content: \"https://printed.example\" }")]
    public void Keeps_ordinary_styles(string css, string expected) => Clean(css).Should().Be(expected);

    [Theory]
    [InlineData("a{background:url(https://evil.example/a)}")]
    [InlineData("a{background:URL('//evil.example/a')}")]
    [InlineData("a{background:\\75\\72\\6c(https://evil.example/a)}")]
    [InlineData("a{background:u\\72l(ht\\74ps://evil.example/a)}")]
    [InlineData("a{background:url(\\\\\\\\evil.example/a)}")]
    [InlineData("a{background:url(\"ht\\\ntps://evil.example/a\")}")]
    [InlineData("a{background:url(/* x */https://evil.example/a)}")]
    [InlineData("@import 'https://evil.example/a';")]
    [InlineData("@\\69mport 'https://evil.example/a';")]
    [InlineData("@import/**/url(https://evil.example/a);")]
    [InlineData("a{background:image-set('https://evil.example/a' 1x)}")]
    [InlineData("a{background:-webkit-image-set(\"https://evil.example/a\" 1x)}")]
    [InlineData("a{content:\"x\nurl(https://evil.example/a)")]
    [InlineData("/* \" */a{background:url(https://evil.example/a)}/* \" */")]
    [InlineData("@namespace url(https://evil.example/a);")]
    public void Drops_outside_addresses_however_they_are_written(string css) => Clean(css).Should().NotContain("evil.example");

    [Fact]
    public void Breaks_an_address_function_filled_from_a_variable() =>
        Clean("a{--x:'https://evil.example/a';background:image-set(var(--x) 1x)}").Should().Contain("image-set(none(").And.NotContain("var(");

    [Fact]
    public void Never_writes_a_character_that_could_end_a_style_element() =>
        Clean("a{content:'</style><script>'} </style>").Should().NotContain("<");
}
