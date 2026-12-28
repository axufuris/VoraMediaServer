using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Application.Thumbnails;
using Vora.Infrastructure.Analysis;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;

namespace Vora.Infrastructure.Thumbnails;

public class FFmpegVideoThumbnailGeneratorService : IVideoThumbnailGeneratorService
{
    private readonly ILogger<FFmpegVideoThumbnailGeneratorService> _logger;

    public FFmpegVideoThumbnailGeneratorService(ILogger<FFmpegVideoThumbnailGeneratorService> logger)
    {
        _logger = logger;
    }

    public async Task<bool> ExtractFrameAsync(string inputPath, TimeSpan at, string outputPath, CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var startInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffmpeg,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-y");
        // -ss before -i seeks fast to the offset; one frame, decent JPEG quality.
        startInfo.ArgumentList.Add("-ss");
        startInfo.ArgumentList.Add(at.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture));
        foreach (var argument in await CoverImageStreams.ProbeIgnoreArgumentsAsync(inputPath, _logger, cancellationToken))
        {
            startInfo.ArgumentList.Add(argument);
        }
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(inputPath);
        startInfo.ArgumentList.Add("-frames:v");
        startInfo.ArgumentList.Add("1");
        startInfo.ArgumentList.Add("-q:v");
        startInfo.ArgumentList.Add("3");
        startInfo.ArgumentList.Add("-an");
        startInfo.ArgumentList.Add("-sn");
        startInfo.ArgumentList.Add(outputPath);

        try
        {
            using var process = new Process { StartInfo = startInfo };
            process.Start();
            _ = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return process.ExitCode == 0 && File.Exists(outputPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ffmpeg single-frame extraction failed for {Input} at {At}", inputPath, at);
            return false;
        }
    }

    public async Task<TimeSpan?> ProbeDurationAsync(string inputPath, CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffprobe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-v");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-show_entries");
        startInfo.ArgumentList.Add("format=duration");
        startInfo.ArgumentList.Add("-of");
        startInfo.ArgumentList.Add("default=nokey=1:noprint_wrappers=1");
        startInfo.ArgumentList.Add(inputPath);

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        var stdout = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
        {
            _logger.LogWarning("ffprobe duration failed for {Input} with exit code {ExitCode}", inputPath, process.ExitCode);
            return null;
        }

        if (double.TryParse(stdout.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return null;
    }

    public async Task<VideoThumbnailGenerationResult> GenerateAsync(
        VideoThumbnailGenerationParameters parameters,
        string partDirectory,
        CancellationToken cancellationToken = default)
    {
        if (parameters.IntervalSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(parameters), "IntervalSeconds must be positive");
        if (parameters.Width <= 0 || parameters.Height <= 0) throw new ArgumentOutOfRangeException(nameof(parameters), "Width and Height must be positive");
        if (parameters.SpriteColumns <= 0) throw new ArgumentOutOfRangeException(nameof(parameters), "SpriteColumns must be positive");

        var duration = await ProbeDurationAsync(parameters.InputPath, cancellationToken)
            ?? throw new InvalidOperationException($"Could not probe duration for {parameters.InputPath}");

        var planned = SpriteSheets.For((int)Math.Ceiling(duration.TotalSeconds / parameters.IntervalSeconds), parameters.SpriteColumns, parameters.Width, parameters.Height);
        var building = FreshBuildingFolder(partDirectory);
        var rowsPerFrame = planned.Count == 1 ? planned.Rows : planned.RowsPerSheet;

        var filter = string.Create(CultureInfo.InvariantCulture,
            $"fps=1/{parameters.IntervalSeconds},scale={parameters.Width}:{parameters.Height}:force_original_aspect_ratio=decrease:flags=fast_bilinear,pad={parameters.Width}:{parameters.Height}:(ow-iw)/2:(oh-ih)/2:color=black,tile={planned.Columns}x{rowsPerFrame}");

        var ignoreCoverImages = await CoverImageStreams.ProbeIgnoreArgumentsAsync(parameters.InputPath, _logger, cancellationToken);
        var output = Path.Combine(building, "sheet-%d.webp");
        var ok = false;
        var exitCode = 0;
        var stderrTail = "";
        var passes = SpritePasses(parameters.HardwareDecoder);
        for (var attempt = 0; attempt < passes.Count; attempt++)
        {
            var pass = passes[attempt];
            if (cancellationToken.IsCancellationRequested) break;
            if (attempt > 0)
            {
                LogRetry(parameters.InputPath, passes[attempt - 1], pass);
                building = FreshBuildingFolder(partDirectory);
            }
            (ok, exitCode, stderrTail) = await RunSpriteProcessAsync(parameters, filter, output, ignoreCoverImages, pass.Hardware, pass.KeyframesOnly, cancellationToken);
            if (ok && File.Exists(SheetIn(building, 0))) break;
        }

        if (!ok || !File.Exists(SheetIn(building, 0)))
        {
            _logger.LogError("ffmpeg sprite generation failed for {Input}. ExitCode={ExitCode}. Stderr tail: {Stderr}",
                parameters.InputPath, exitCode, stderrTail);
            throw new InvalidOperationException($"ffmpeg sprite generation failed for {parameters.InputPath}");
        }

        var written = 0;
        while (written < planned.Count && File.Exists(SheetIn(building, written))) written++;
        var layout = SpriteSheets.For(Math.Min(planned.Tiles, written * planned.RowsPerSheet * planned.Columns), planned.Columns, planned.TileWidth, planned.TileHeight);
        await TrimLastSheetAsync(building, layout, rowsPerFrame, SpriteSheets.WebpQuality(parameters.JpegQuality), cancellationToken);
        PublishSheets(building, partDirectory, layout.Count);

        return new VideoThumbnailGenerationResult
        {
            SpriteCount = layout.Tiles,
            SpriteColumns = layout.Columns,
            Sheets = layout.Count,
            Width = parameters.Width,
            Height = parameters.Height,
            IntervalSeconds = parameters.IntervalSeconds,
            SourceDuration = duration
        };
    }

    public async Task SplitSpriteAsync(string spritePath, SpriteSheets layout, int quality, string partDirectory, CancellationToken cancellationToken = default)
    {
        var building = FreshBuildingFolder(partDirectory);
        if (layout.Count == 1)
        {
            File.Copy(spritePath, SheetIn(building, 0));
        }
        else
        {
            var bands = string.Join(';', Enumerable.Range(0, layout.Count).Select(sheet => string.Create(CultureInfo.InvariantCulture,
                $"[s{sheet}]crop={layout.SheetWidth}:{layout.HeightOf(sheet)}:0:{sheet * layout.RowsPerSheet * layout.TileHeight}[o{sheet}]")));
            var split = string.Concat(Enumerable.Range(0, layout.Count).Select(sheet => $"[s{sheet}]"));
            var arguments = new List<string> { "-y", "-v", "error", "-i", spritePath, "-filter_complex", $"[0:v]split={layout.Count}{split};{bands}" };
            for (var sheet = 0; sheet < layout.Count; sheet++)
            {
                arguments.AddRange(["-map", $"[o{sheet}]"]);
                arguments.AddRange(WebpOutput(quality, SheetIn(building, sheet)));
            }
            var (ok, exitCode, stderrTail) = await RunFfmpegAsync(arguments, cancellationToken);
            if (!ok || !File.Exists(SheetIn(building, layout.Count - 1)))
            {
                throw new InvalidOperationException($"ffmpeg could not split {spritePath} into sheets (exit {exitCode}): {stderrTail}");
            }
        }
        PublishSheets(building, partDirectory, layout.Count);
    }

    public async Task<byte[]?> StitchSheetsAsync(IReadOnlyList<string> sheetPaths, int quality, CancellationToken cancellationToken = default)
    {
        if (sheetPaths.Count == 0) return null;
        var arguments = new List<string> { "-v", "error" };
        foreach (var sheet in sheetPaths) arguments.AddRange(["-i", sheet]);
        if (sheetPaths.Count > 1)
        {
            var inputs = string.Concat(Enumerable.Range(0, sheetPaths.Count).Select(i => $"[{i}:v]"));
            arguments.AddRange(["-filter_complex", string.Create(CultureInfo.InvariantCulture, $"{inputs}vstack=inputs={sheetPaths.Count}")]);
        }
        arguments.AddRange(["-frames:v", "1", "-c:v", "libwebp", "-quality", quality.ToString(CultureInfo.InvariantCulture), "-preset", "picture", "-f", "image2pipe", "pipe:1"]);

        var startInfo = FfmpegStart(arguments);
        startInfo.RedirectStandardOutput = true;
        using var process = new Process { StartInfo = startInfo };
        var stderr = new StringBuilder();
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) stderr.AppendLine(e.Data); };
        process.Start();
        process.BeginErrorReadLine();
        await using var kill = KillOnCancel(process, cancellationToken);
        using var image = new MemoryStream();
        await process.StandardOutput.BaseStream.CopyToAsync(image, cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode == 0 && image.Length > 0) return image.ToArray();

        _logger.LogWarning("ffmpeg could not join {Sheets} scrub-bar sheets into one sprite (exit {ExitCode}): {Stderr}", sheetPaths.Count, process.ExitCode, Tail(stderr.ToString(), 1000));
        return null;
    }

    private async Task TrimLastSheetAsync(string building, SpriteSheets layout, int rowsPerFrame, int quality, CancellationToken cancellationToken)
    {
        var last = layout.Count - 1;
        if (layout.RowsOf(last) == rowsPerFrame) return;

        var sheet = SheetIn(building, last);
        var trimmed = sheet + ".trim.webp";
        var arguments = new List<string> { "-y", "-v", "error", "-i", sheet, "-vf", string.Create(CultureInfo.InvariantCulture, $"crop={layout.SheetWidth}:{layout.HeightOf(last)}:0:0") };
        arguments.AddRange(WebpOutput(quality, trimmed));
        var (ok, exitCode, stderrTail) = await RunFfmpegAsync(arguments, cancellationToken);
        if (!ok || !File.Exists(trimmed))
        {
            throw new InvalidOperationException($"ffmpeg could not trim the last scrub-bar sheet (exit {exitCode}): {stderrTail}");
        }
        File.Move(trimmed, sheet, overwrite: true);
    }

    private static IEnumerable<string> WebpOutput(int quality, string path) =>
        ["-frames:v", "1", "-c:v", "libwebp", "-quality", quality.ToString(CultureInfo.InvariantCulture), "-preset", "picture", "-f", "image2", path];

    private static string SheetIn(string folder, int sheet) => Path.Combine(folder, VideoThumbnailStorageService.SheetFileName(sheet));

    private static string FreshBuildingFolder(string partDirectory)
    {
        var building = Path.Combine(partDirectory, ".building");
        if (Directory.Exists(building)) Directory.Delete(building, recursive: true);
        Directory.CreateDirectory(building);
        return building;
    }

    private void PublishSheets(string building, string partDirectory, int sheets)
    {
        foreach (var replaced in Directory.EnumerateFiles(partDirectory))
        {
            var name = Path.GetFileName(replaced);
            if (name is SpriteSheets.WholeSpriteName or "thumbnails.vtt" or "sprite.jpg" || (name.StartsWith("sheet-", StringComparison.Ordinal) && name.EndsWith(".webp", StringComparison.Ordinal)))
            {
                File.Delete(replaced);
            }
        }
        for (var sheet = 0; sheet < sheets; sheet++)
        {
            File.Move(SheetIn(building, sheet), SheetIn(partDirectory, sheet));
        }
        try
        {
            Directory.Delete(building, recursive: true);
        }
        catch (IOException ex)
        {
            _logger.LogDebug(ex, "Could not remove the scrub-bar building folder {Folder}", building);
        }
    }

    private static ProcessStartInfo FfmpegStart(IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffmpeg,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);
        return startInfo;
    }

    private static CancellationTokenRegistration KillOnCancel(Process process, CancellationToken cancellationToken) =>
        cancellationToken.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });

    private static async Task<(bool Ok, int ExitCode, string StderrTail)> RunFfmpegAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = FfmpegStart(arguments) };
        var stderr = new StringBuilder();
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) stderr.AppendLine(e.Data); };
        process.Start();
        process.BeginErrorReadLine();
        await using var kill = KillOnCancel(process, cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return (process.ExitCode == 0, process.ExitCode, Tail(stderr.ToString(), 1000));
    }

    private sealed record SpritePass(HardwareAccelerator? Hardware, bool KeyframesOnly);

    private static List<SpritePass> SpritePasses(HardwareAccelerator? hardware)
    {
        var passes = new List<SpritePass>();
        if (hardware is not null) passes.Add(new SpritePass(hardware, KeyframesOnly: true));
        passes.Add(new SpritePass(null, KeyframesOnly: true));
        if (hardware is not null) passes.Add(new SpritePass(hardware, KeyframesOnly: false));
        passes.Add(new SpritePass(null, KeyframesOnly: false));
        return passes;
    }

    private void LogRetry(string inputPath, SpritePass failed, SpritePass pass)
    {
        if (failed.KeyframesOnly == pass.KeyframesOnly)
        {
            _logger.LogWarning("Hardware-accelerated sprite generation failed for {Input}; retrying in software.", inputPath);
        }
        else
        {
            _logger.LogInformation("Decoding only keyframes gave no scrub-bar frames for {Input} (often an open-GOP encode); decoding every frame {Decoder}.",
                inputPath, pass.Hardware is null ? "in software" : "on the GPU");
        }
    }

    private static Task<(bool Ok, int ExitCode, string StderrTail)> RunSpriteProcessAsync(
        VideoThumbnailGenerationParameters parameters, string filter, string outputPattern, IReadOnlyList<string> ignoreCoverImages, HardwareAccelerator? hardware, bool keyframesOnly, CancellationToken cancellationToken)
    {
        var arguments = new List<string> { "-y" };
        if (hardware is not null) arguments.AddRange(HardwareArguments.InitAndDecode(hardware, keepFramesOnGpu: false));
        if (keyframesOnly) arguments.AddRange(["-skip_frame", "nokey"]);
        arguments.AddRange(ignoreCoverImages);
        arguments.AddRange(["-i", parameters.InputPath, "-vf", filter, "-an", "-sn",
            "-c:v", "libwebp", "-quality", SpriteSheets.WebpQuality(parameters.JpegQuality).ToString(CultureInfo.InvariantCulture), "-preset", "picture",
            "-f", "image2", "-start_number", "0", outputPattern]);
        return RunFfmpegAsync(arguments, cancellationToken);
    }

    private static string Tail(string text, int chars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= chars) return text;
        return text[^chars..];
    }
}
