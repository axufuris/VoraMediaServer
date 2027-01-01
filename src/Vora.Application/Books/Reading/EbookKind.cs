namespace Vora.Application.Books.Reading;

internal enum EbookKind
{
    Other,
    Page,
    Drawing,
    Style,
    Picture,
    Font,
    Sound,
    Film
}

internal static class EbookKinds
{
    public const string PageType = "application/xhtml+xml";
    public const string DrawingType = "image/svg+xml";

    public static EbookKind Of(string mediaType) => mediaType switch
    {
        PageType or "text/html" or "text/x-oeb1-document" => EbookKind.Page,
        DrawingType => EbookKind.Drawing,
        "text/css" or "text/x-oeb1-css" => EbookKind.Style,
        "image/jpeg" or "image/jpg" or "image/png" or "image/gif" or "image/webp" or "image/bmp" => EbookKind.Picture,
        "audio/mpeg" or "audio/mp4" or "audio/aac" or "audio/ogg" or "audio/opus" => EbookKind.Sound,
        "video/mp4" or "video/webm" => EbookKind.Film,
        "application/vnd.ms-opentype" or "application/x-truetype-font" or "application/x-opentype-font" => EbookKind.Font,
        _ when mediaType.StartsWith("font/", StringComparison.Ordinal)
            || mediaType.StartsWith("application/font-", StringComparison.Ordinal)
            || mediaType.StartsWith("application/x-font", StringComparison.Ordinal) => EbookKind.Font,
        _ => EbookKind.Other
    };

    public static string ServedType(EbookKind kind, string declared) => kind switch
    {
        EbookKind.Page => PageType,
        EbookKind.Style => "text/css",
        _ => declared
    };

    public static string? FontType(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith("OTTO"u8)) return "font/otf";
        if (content.StartsWith("wOFF"u8)) return "font/woff";
        if (content.StartsWith("wOF2"u8)) return "font/woff2";
        if (content.StartsWith("ttcf"u8)) return "font/collection";
        return content.StartsWith((ReadOnlySpan<byte>)[0, 1, 0, 0]) || content.StartsWith("true"u8) ? "font/ttf" : null;
    }
}
