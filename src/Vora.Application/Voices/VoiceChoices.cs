using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Voices;

/// <param name="Speed">How fast a profile is read to. The server has no default of its own for it.</param>
public sealed record VoiceChoices(string? Ebook, string? Comic, string? ComicNarrator, double? Speed = null)
{
    public const double SlowestSpeed = 0.75;
    public const double NormalSpeed = 1;
    public const double FastestSpeed = 2;

    public static readonly VoiceChoices BuiltIn = new(VoiceCatalog.DefaultId, VoiceCatalog.DefaultId, VoiceCatalog.NarratorId, NormalSpeed);

    public static VoiceChoices Of(ServerSetting settings) => new(settings.DefaultEbookVoice, settings.DefaultComicVoice, settings.DefaultComicNarratorVoice);

    public static VoiceChoices Of(UserProfile profile) => new(profile.EbookVoice, profile.ComicVoice, profile.ComicNarratorVoice, profile.ReadAloudSpeed);

    public VoiceChoices Checked() => new(Checked(Ebook), Checked(Comic), Checked(ComicNarrator), Checked(Speed));

    public VoiceChoices Over(VoiceChoices fallback) => new(
        VoiceCatalog.Find(Ebook)?.Id ?? fallback.Ebook,
        VoiceCatalog.Find(Comic)?.Id ?? fallback.Comic,
        VoiceCatalog.Find(ComicNarrator)?.Id ?? fallback.ComicNarrator,
        Speed ?? fallback.Speed);

    public void StoreIn(ServerSetting settings)
    {
        settings.DefaultEbookVoice = Ebook;
        settings.DefaultComicVoice = Comic;
        settings.DefaultComicNarratorVoice = ComicNarrator;
    }

    public void StoreIn(UserProfile profile)
    {
        profile.EbookVoice = Ebook;
        profile.ComicVoice = Comic;
        profile.ComicNarratorVoice = ComicNarrator;
        // An app from before the speed doesn't send one, and must not undo the one that was picked.
        profile.ReadAloudSpeed = Speed ?? profile.ReadAloudSpeed;
    }

    private static double? Checked(double? speed) => speed is null or (>= SlowestSpeed and <= FastestSpeed)
        ? speed
        : throw new ArgumentException(FormattableString.Invariant($"The speed must be between {SlowestSpeed} and {FastestSpeed}."), nameof(speed));

    private static string? Checked(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return VoiceCatalog.Find(id)?.Id ?? throw new ArgumentException("There is no such voice.", nameof(id));
    }
}

public sealed record VoiceChoicesVM(VoiceChoices Chosen, VoiceChoices Otherwise);
