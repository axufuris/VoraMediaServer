namespace Vora.Application.Books.Translation;

public sealed record TranslationLanguage(string Code, string Name);

public static class TranslationLanguages
{
    public static readonly IReadOnlyList<TranslationLanguage> All =
    [
        new("ar", "Arabic"), new("bg", "Bulgarian"), new("ca", "Catalan"), new("zh-Hans", "Chinese (Simplified)"), new("zh-Hant", "Chinese (Traditional)"),
        new("hr", "Croatian"), new("cs", "Czech"), new("da", "Danish"), new("nl", "Dutch"), new("en", "English"), new("et", "Estonian"),
        new("fi", "Finnish"), new("fr", "French"), new("de", "German"), new("el", "Greek"), new("he", "Hebrew"), new("hi", "Hindi"),
        new("hu", "Hungarian"), new("id", "Indonesian"), new("it", "Italian"), new("ja", "Japanese"), new("ko", "Korean"), new("lv", "Latvian"),
        new("lt", "Lithuanian"), new("no", "Norwegian"), new("fa", "Persian"), new("pl", "Polish"), new("pt-BR", "Portuguese (Brazil)"),
        new("pt-PT", "Portuguese (Portugal)"), new("ro", "Romanian"), new("ru", "Russian"), new("sr", "Serbian"), new("sk", "Slovak"),
        new("sl", "Slovenian"), new("es", "Spanish"), new("sv", "Swedish"), new("th", "Thai"), new("tr", "Turkish"), new("uk", "Ukrainian"), new("vi", "Vietnamese")
    ];

    public static TranslationLanguage? Find(string? code) => All.FirstOrDefault(language => string.Equals(language.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));
}
