namespace Vora.Transcoding;

internal static class HlsAudio
{
    public const int DolbyDigitalChannels = 6;

    public static bool CanCopy(string? codec) =>
        codec?.ToLowerInvariant() is "aac" or "mp3" or "ac3" or "eac3";

    public static bool OnlyInFragmentedMp4(string? codec) =>
        codec?.ToLowerInvariant() is "flac";
}
