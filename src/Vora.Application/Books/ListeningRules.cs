using Vora.Application.Books.ViewModels;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Books;

public static class ListeningRules
{
    public const double MinimumSeconds = 30;
    public const double EndingSeconds = 30;
    public const double SamePlaceSeconds = 0.5;
    public const double SlowestSpeed = 0.5;
    public const double FastestSpeed = 3.5;

    private static readonly string[] CreditsTitles = ["closingcredits", "endcredits", "credits", "outro", "endcredit", "closing"];

    public static double? Speed(double? speed) =>
        speed is { } wanted && double.IsFinite(wanted) ? Math.Round(Math.Clamp(wanted, SlowestSpeed, FastestSpeed), 2) : null;

    public static bool IsStillThere(UserReadingState? state, double positionSeconds) =>
        state is { LastReadAt: not null, IsFinished: false, IsHiddenFromContinue: false, PositionSeconds: { } saved } && Math.Abs(saved - positionSeconds) < SamePlaceSeconds;

    public static bool IsCredits(string? chapterTitle) => CreditsTitles.Contains(BookNames.Key(chapterTitle));

    public static bool IsAtTheEnd(BookFacts book, double positionSeconds)
    {
        if (book.LengthSeconds <= EndingSeconds) return book.LengthSeconds > 0 && positionSeconds >= book.LengthSeconds - 1;
        if (positionSeconds >= book.LengthSeconds - EndingSeconds) return true;
        return book.CreditsStartSeconds is { } credits && credits >= book.LengthSeconds / 2 && positionSeconds >= credits;
    }

    public static double ProgressAt(BookFacts book, double positionSeconds) =>
        book.LengthSeconds <= 0 ? 0 : Math.Clamp(positionSeconds / book.LengthSeconds, 0, 1);

    public static ReadingStateVM Describe(Guid bookId, UserReadingState? state) => state == null
        ? new ReadingStateVM { BookId = bookId }
        : new ReadingStateVM
        {
            BookId = bookId,
            Locator = state.Locator,
            DeviceName = state.DeviceName,
            PositionSeconds = state.PositionSeconds ?? 0,
            Progress = state.Progress,
            IsFinished = state.IsFinished,
            TimesFinished = state.TimesFinished,
            PlaybackSpeed = state.PlaybackSpeed,
            StartedAt = state.StartedAt,
            FinishedAt = state.FinishedAt,
            LastListenedAt = state.LastReadAt
        };
}
