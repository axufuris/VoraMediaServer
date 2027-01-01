using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Voices;

public sealed record VoiceChoices(string? Ebook, string? Comic, string? ComicNarrator)
{
    public static readonly VoiceChoices BuiltIn = new(VoiceCatalog.DefaultId, VoiceCatalog.DefaultId, VoiceCatalog.NarratorId);

    public static VoiceChoices Of(ServerSetting settings) => new(settings.DefaultEbookVoice, settings.DefaultComicVoice, settings.DefaultComicNarratorVoice);

    public static VoiceChoices Of(UserProfile profile) => new(profile.EbookVoice, profile.ComicVoice, profile.ComicNarratorVoice);

    public VoiceChoices Checked() => new(Checked(Ebook), Checked(Comic), Checked(ComicNarrator));

    public VoiceChoices Over(VoiceChoices fallback) => new(
        VoiceCatalog.Find(Ebook)?.Id ?? fallback.Ebook,
        VoiceCatalog.Find(Comic)?.Id ?? fallback.Comic,
        VoiceCatalog.Find(ComicNarrator)?.Id ?? fallback.ComicNarrator);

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
    }

    private static string? Checked(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return VoiceCatalog.Find(id)?.Id ?? throw new ArgumentException("There is no such voice.", nameof(id));
    }
}

public sealed record VoiceChoicesVM(VoiceChoices Chosen, VoiceChoices Otherwise);
