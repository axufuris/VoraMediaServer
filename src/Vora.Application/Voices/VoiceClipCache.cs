using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Voices;

public sealed class VoiceClipCache(string folder, long maxBytes, ILogger<VoiceClipCache> logger)
{
    private const string SoundExtension = ".mp3";
    private const string NoteExtension = ".json";
    private const double KeptAfterPruning = 0.9;

    private readonly Lock _gate = new();
    private long? _total;

    public static string NameOf(string text, string voice, double speed) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"2|{voice}|{speed:0.00}|{text}")))[..32];

    public SpokenClip? Find(string name)
    {
        try
        {
            if (!File.Exists(PathOf(name, SoundExtension))) return null;
            var clip = JsonSerializer.Deserialize<SpokenClip>(File.ReadAllBytes(PathOf(name, NoteExtension)));
            File.SetLastWriteTimeUtc(PathOf(name, SoundExtension), DateTime.UtcNow);
            return clip;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public string? FindSound(string name)
    {
        var path = PathOf(name, SoundExtension);
        return File.Exists(path) ? path : null;
    }

    public void Add(string name, SpokenClip clip, byte[] sound)
    {
        Directory.CreateDirectory(folder);
        var note = JsonSerializer.SerializeToUtf8Bytes(clip);
        Write(PathOf(name, NoteExtension), note);
        Write(PathOf(name, SoundExtension), sound);
        lock (_gate)
        {
            _total = _total is { } known ? known + note.Length + sound.Length : Measure();
            if (_total > maxBytes) Prune();
        }
    }

    private static void Write(string path, byte[] content)
    {
        var unfinished = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(unfinished, content);
        File.Move(unfinished, path, overwrite: true);
    }

    private void Prune()
    {
        var target = (long)(maxBytes * KeptAfterPruning);
        var total = Measure();
        foreach (var sound in new DirectoryInfo(folder).EnumerateFiles("*" + SoundExtension).OrderBy(file => file.LastWriteTimeUtc).ToList())
        {
            if (total <= target) break;
            try
            {
                var note = new FileInfo(Path.ChangeExtension(sound.FullName, NoteExtension));
                var size = sound.Length + (note.Exists ? note.Length : 0);
                sound.Delete();
                note.Delete();
                total -= size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogDebug(ex, "Could not remove the spoken clip {Path}.", sound.FullName);
            }
        }
        _total = total;
    }

    private long Measure() => new DirectoryInfo(folder).EnumerateFiles().Sum(file => file.Length);

    private string PathOf(string name, string extension) => Path.Combine(folder, name + extension);
}
