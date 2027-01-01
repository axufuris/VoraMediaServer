namespace Vora.Application.Voices;

public sealed record SpokenSounds(float[] Samples, IReadOnlyList<double> SoundStarts)
{
    public const int SamplesPerSecond = 24_000;
}

public sealed record VoiceFiles(string Speaker, string Voice);

public interface ISpeechEngine
{
    bool CanSay(char sound);
    Task<SpokenSounds> SpeakAsync(string sounds, double speed, VoiceFiles files, CancellationToken cancellationToken = default);
}

public interface IVoiceEncoder
{
    Task<byte[]> ToMp3Async(float[] samples, int samplesPerSecond, CancellationToken cancellationToken = default);
}

public interface IVoiceFiles
{
    bool AreReady { get; }
    Task<VoiceFiles> GetAsync(Voice voice, CancellationToken cancellationToken = default);
}

public sealed class VoiceFolder(string folder) : IVoiceFiles
{
    public const string FolderName = "voices";

    public bool AreReady => File.Exists(Path.Combine(folder, VoiceCatalog.Speaker.FileName)) && VoiceCatalog.All.All(voice => File.Exists(Path.Combine(folder, voice.File.FileName)));

    public Task<VoiceFiles> GetAsync(Voice voice, CancellationToken cancellationToken = default) =>
        Task.FromResult(new VoiceFiles(Path.Combine(folder, VoiceCatalog.Speaker.FileName), Path.Combine(folder, voice.File.FileName)));
}
