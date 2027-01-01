namespace Vora.Application.Books.Files.Kindle;

internal static class KindleLandmarks
{
    public static string? TypeOf(string guideType) => guideType.Trim().ToLowerInvariant() switch
    {
        "cover" => "cover",
        "toc" => "toc",
        "text" or "start" => "bodymatter",
        "title-page" => "titlepage",
        "copyright-page" => "copyright-page",
        "dedication" => "dedication",
        "epigraph" => "epigraph",
        "foreword" => "foreword",
        "preface" => "preface",
        "acknowledgements" => "acknowledgments",
        "glossary" => "glossary",
        "bibliography" => "bibliography",
        "index" => "index",
        _ => null
    };
}
