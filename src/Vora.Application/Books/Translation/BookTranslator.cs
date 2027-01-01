using Microsoft.Extensions.Logging;
using Vora.Application.Ai;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Books.Translation;

public enum TranslationOutcome
{
    Translated,
    NotFound,
    NotAllowed,
    Unavailable
}

public sealed record TranslationResult(TranslationOutcome Outcome, string Text);

public class TranslationOptionsVM
{
    public bool IsAvailable { get; set; }
    public bool IsSentToOpenAi { get; set; }
    public int LongestText { get; set; }
    public List<TranslationLanguageVM> Languages { get; set; } = [];
}

public class TranslationLanguageVM
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public interface IBookTranslator
{
    Task<TranslationOptionsVM> GetOptionsAsync(CancellationToken cancellationToken = default);
    Task<TranslationResult> TranslateAsync(Guid profileId, Guid bookId, string? text, string? to, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public sealed class BookTranslator(IBookRepository books, ISystemSettingsRepository settings, IOpenAiClient ai, ILogger<BookTranslator> logger) : IBookTranslator
{
    public const string UsageId = "book_translation";
    public const int LongestText = 1_500;
    public const string NoText = "Select some words to translate.";
    public const string UnknownLanguage = "Vora can't translate into that language.";
    public const string NoReply = "The AI can't be reached right now. Try again later.";
    public const string NoAnswer = "The AI didn't give a usable answer. Try again in a moment.";
    public const string LimitReached = "This server has used up its AI allowance for this month.";
    public static readonly string TooLong = $"Select up to {LongestText:N0} characters at a time.";
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(90);

    private const int Attempts = 2;

    public async Task<TranslationOptionsVM> GetOptionsAsync(CancellationToken cancellationToken = default)
    {
        var connection = await AiConnection.LoadAsync(settings);
        if (!await IsOnAsync(connection)) return new TranslationOptionsVM();
        return new TranslationOptionsVM
        {
            IsAvailable = true,
            IsSentToOpenAi = connection.IsOpenAi,
            LongestText = LongestText,
            Languages = TranslationLanguages.All.Select(language => new TranslationLanguageVM { Code = language.Code, Name = language.Name }).ToList()
        };
    }

    public async Task<TranslationResult> TranslateAsync(Guid profileId, Guid bookId, string? text, string? to, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (!await IsOnAsync(await AiConnection.LoadAsync(settings)) || await books.GetFactsAsync(bookId, access, cancellationToken) is not { Format: BookFormat.EBook })
        {
            return new TranslationResult(TranslationOutcome.NotFound, string.Empty);
        }

        var words = text?.Trim() ?? string.Empty;
        if (!words.Any(char.IsLetter)) return new TranslationResult(TranslationOutcome.NotAllowed, NoText);
        if (words.Length > LongestText) return new TranslationResult(TranslationOutcome.NotAllowed, TooLong);
        if (TranslationLanguages.Find(to) is not { } language) return new TranslationResult(TranslationOutcome.NotAllowed, UnknownLanguage);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(LongestWait);
        try
        {
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                var answer = await ai.CompleteJsonAsync(UsageId, TranslationPrompt.For(words, language), limit.Token, temperature: 0.2, profileId: profileId);
                if (TranslationPrompt.Read(answer) is { } translation) return new TranslationResult(TranslationOutcome.Translated, translation);
            }
            return new TranslationResult(TranslationOutcome.Unavailable, NoAnswer);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Words from book {BookId} could not be translated.", bookId);
            var isLimit = ex.GetType() == typeof(InvalidOperationException) && ex.Message.Contains("limit", StringComparison.OrdinalIgnoreCase);
            return new TranslationResult(TranslationOutcome.Unavailable, isLimit ? LimitReached : NoReply);
        }
    }

    private async Task<bool> IsOnAsync(AiConnection connection) => connection.CanChat && (await settings.GetSettingsAsync()).EnableBookTranslation;
}
