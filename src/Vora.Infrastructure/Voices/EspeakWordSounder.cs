using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Application.Voices;

namespace Vora.Infrastructure.Voices;

public sealed class EspeakWordSounder(ILogger<EspeakWordSounder> logger, string program) : IWordSounder
{
    private const int MostKept = 20_000;
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<(string Word, string Language), string> _known = new();
    private bool _isMissing;

    public async Task<IReadOnlyDictionary<string, string>> SoundOutAsync(IReadOnlyCollection<string> words, string language, CancellationToken cancellationToken = default)
    {
        var asked = words.Where(word => !_known.ContainsKey((word, language))).ToList();
        if (asked.Count > 0 && !_isMissing) await AskAsync(asked, language, cancellationToken);
        return words.Where(word => _known.ContainsKey((word, language))).ToDictionary(word => word, word => _known[(word, language)]);
    }

    private async Task AskAsync(List<string> words, string language, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo
        {
            FileName = program,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8
        };
        if (Path.IsPathRooted(program)) start.ArgumentList.Add($"--path={Path.GetDirectoryName(program)}");
        foreach (var argument in (string[])["-q", "-b", "1", "--ipa", "--tie=^", "-v", language == VoiceCatalog.British ? "en-gb" : "en-us", "--stdin"]) start.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            _isMissing = true;
            logger.LogInformation("espeak-ng is not installed, so Vora guesses how words outside its word list are said.");
            return;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeLimit);
        try
        {
            var said = process.StandardOutput.ReadToEndAsync(limit.Token);
            await process.StandardInput.WriteAsync(string.Join("\n\n", words).AsMemory(), limit.Token);
            process.StandardInput.Close();
            var lines = (await said).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            await process.WaitForExitAsync(limit.Token);
            if (lines.Length != words.Count)
            {
                logger.LogDebug("espeak-ng answered {Lines} lines for {Words} words.", lines.Length, words.Count);
                return;
            }
            if (_known.Count > MostKept) _known.Clear();
            foreach (var (word, line) in words.Zip(lines)) _known[(word, language)] = EspeakSounds.ToVoice(line, language == VoiceCatalog.British);
        }
        catch (Exception ex) when (ex is IOException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogDebug(ex, "espeak-ng did not answer.");
        }
        finally
        {
            Stop(process);
        }
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
        }
    }
}
