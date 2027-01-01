namespace Vora.Application.ReaderApps.Opds;

public static class OpdsMediaTypes
{
    public static string? Of(string container) => container switch
    {
        "epub" => "application/epub+zip",
        "mobi" => "application/x-mobipocket-ebook",
        "azw3" => "application/x-mobi8-ebook",
        "pdf" => "application/pdf",
        "cbz" => "application/vnd.comicbook+zip",
        "cbr" => "application/vnd.comicbook-rar",
        "cb7" => "application/x-cb7",
        "cbt" => "application/vnd.comicbook+tar",
        _ => null
    };
}
