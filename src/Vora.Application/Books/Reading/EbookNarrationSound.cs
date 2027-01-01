using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vora.Application.Books.Files;
using Vora.Application.Books.Scanning;
using Vora.Application.Logging;
using Vora.Application.Maintenance;

namespace Vora.Application.Books.Reading;

public sealed record EbookSound(IReadOnlyList<BookFile> Files, IReadOnlyDictionary<string, double> Lengths)
{
    public double LengthSeconds => Files.Sum(file => file.DurationSeconds);
}

public interface IEbookNarrationSound
{
    Task<EbookSound?> GetAsync(Ebook book, string transcodeFolder, CancellationToken cancellationToken = default);
}

public sealed class EbookNarrationSound(IAudiobookProbe probe, ILogger<EbookNarrationSound> logger) : IEbookNarrationSound
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(24);

    private const string FolderPrefix = "narration_";
    private const string LengthsName = "lengths.json";
    private const int ProbesAtOnce = 4;

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _making = new(StringComparer.Ordinal);

    private sealed record SoundFile(string PathInBook, string Name, double Seconds, string? Codec);

    public async Task<EbookSound?> GetAsync(Ebook book, string transcodeFolder, CancellationToken cancellationToken = default)
    {
        if (book.NarrationAudio.Count == 0) return null;
        using var inBook = logger.BeginScope(new LogSubject { Item = Path.GetFileName(book.FilePath), Job = ReadingJobs.Audio });
        var parent = Path.Combine(transcodeFolder, AppStorageFolders.AudioCacheFolderName);
        if (Fingerprint(book.FilePath) is not { } fingerprint) return null;
        var folder = Path.Combine(parent, FolderPrefix + fingerprint);
        if (await ReadAsync(folder, cancellationToken) is { } ready) return Sound(book, folder, ready);

        var gate = _making.GetOrAdd(folder, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            var files = await ReadAsync(folder, cancellationToken) ?? await MakeAsync(book, parent, folder, cancellationToken);
            return Sound(book, folder, files);
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not take the narration out of {FilePath}.", book.FilePath);
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<List<SoundFile>> MakeAsync(Ebook book, string parent, string folder, CancellationToken cancellationToken)
    {
        SweepOldFolders(parent, folder);
        var unfinished = folder + "_" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(unfinished);
        try
        {
            var taken = new List<(string PathInBook, string Name)>();
            var bytesLeft = EbookLimits.MostNarrationBytes;
            foreach (var pathInBook in book.NarrationAudio)
            {
                var name = taken.Count.ToString("00000", CultureInfo.InvariantCulture);
                var target = Path.Combine(unfinished, name);
                await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    await using (var sound = book.OpenNarrationAudio(pathInBook)) bytesLeft -= await CopyAsync(sound, output, bytesLeft, cancellationToken);
                    output.Position = 0;
                    if (NarrationSoundFormat.ExtensionFor(output) is { } extension) name += extension;
                }
                if (Path.HasExtension(name))
                {
                    File.Move(target, Path.Combine(unfinished, name));
                    taken.Add((pathInBook, name));
                }
                else
                {
                    File.Delete(target);
                    logger.LogWarning("{PathInBook} in {FilePath} is not a sound Vora can play, so that part is left out of the narration.", pathInBook, book.FilePath);
                }
            }

            var files = new SoundFile?[taken.Count];
            await Parallel.ForEachAsync(Enumerable.Range(0, taken.Count), new ParallelOptions { MaxDegreeOfParallelism = ProbesAtOnce, CancellationToken = cancellationToken }, async (index, token) =>
            {
                var (pathInBook, name) = taken[index];
                if (await probe.ReadAsync(Path.Combine(unfinished, name), token) is { DurationSeconds: > 0 } facts)
                {
                    files[index] = new SoundFile(pathInBook, name, facts.DurationSeconds, facts.Codec);
                }
            });

            var readable = files.OfType<SoundFile>().ToList();
            if (readable.Count == 0) return readable;
            await File.WriteAllTextAsync(Path.Combine(unfinished, LengthsName), JsonSerializer.Serialize(readable), cancellationToken);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            Directory.Move(unfinished, folder);
            return readable;
        }
        finally
        {
            if (Directory.Exists(unfinished)) Directory.Delete(unfinished, recursive: true);
        }
    }

    private static async Task<long> CopyAsync(Stream from, Stream to, long most, CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        long copied = 0;
        int read;
        while ((read = await from.ReadAsync(buffer, cancellationToken)) > 0)
        {
            copied += read;
            if (copied > most) throw new BookFileException(BookFileProblem.TooLarge, "The book's narration is too long.");
            await to.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
        return copied;
    }

    private static EbookSound? Sound(Ebook book, string folder, List<SoundFile> files)
    {
        if (files.Count == 0) return null;
        var lengths = files.ToDictionary(file => file.PathInBook, file => file.Seconds, StringComparer.Ordinal);
        foreach (var missing in book.NarrationAudio.Where(audio => !lengths.ContainsKey(audio))) lengths[missing] = 0;
        return new EbookSound(files.Select(file => new BookFile(Path.Combine(folder, file.Name), file.Seconds, file.Codec)).ToList(), lengths);
    }

    private static async Task<List<SoundFile>?> ReadAsync(string folder, CancellationToken cancellationToken)
    {
        try
        {
            var files = JsonSerializer.Deserialize<List<SoundFile>>(await File.ReadAllTextAsync(Path.Combine(folder, LengthsName), cancellationToken));
            if (files == null || files.Any(file => !File.Exists(Path.Combine(folder, file.Name)))) return null;
            Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow);
            return files;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void SweepOldFolders(string parent, string keep)
    {
        if (!Directory.Exists(parent)) return;
        foreach (var old in Directory.EnumerateDirectories(parent, FolderPrefix + "*"))
        {
            if (string.Equals(old, keep, StringComparison.Ordinal) || Directory.GetLastWriteTimeUtc(old) > DateTime.UtcNow - KeptFor) continue;
            try
            {
                Directory.Delete(old, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogDebug(ex, "Could not remove {Folder} yet.", old);
            }
        }
    }

    private static string? Fingerprint(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) return null;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{path}|{file.Length}|{file.LastWriteTimeUtc.Ticks}")))[..24].ToLowerInvariant();
    }
}
