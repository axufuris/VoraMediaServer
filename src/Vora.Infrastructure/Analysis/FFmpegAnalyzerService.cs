using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Analysis.Results;
using Vora.Application.Settings;
using Vora.Application.Subtitles;
using Vora.Infrastructure.Processes;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;

namespace Vora.Infrastructure.Analysis;

public class FFmpegAnalyzerService : IMediaAnalyzerService
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromHours(2);
    private static readonly TimeSpan VideoStreamProbeTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SubtitleCueReadTimeout = TimeSpan.FromSeconds(60);
    private const int MeanVolumeSampleSeconds = 600;
    // Black-frame detection only needs to know a frame is (nearly) all black, which
    // is resolution-independent. Downscaling to this height on the GPU before
    // pulling frames back shrinks the GPU→CPU copy ~30x and makes the CPU
    // blackdetect filter cheap — that CPU filtering, not the decode, was the wall.
    private const int BlackDetectHeight = 240;
    private static readonly Regex SilenceStartRegex = new(@"silence_start:\s*(?<Time>-?\d+(\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex SilenceEndRegex = new(@"silence_end:\s*(?<Time>-?\d+(\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex BlackStartRegex = new(@"black_start[:=]\s*(?<Time>\d+(\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex BlackEndRegex = new(@"black_end[:=]\s*(?<Time>\d+(\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex MeanVolumeRegex = new(@"mean_volume:\s*(?<Db>-?\d+(\.\d+)?)\s*dB", RegexOptions.Compiled);
    private static readonly Regex PictureFrameRegex = new(@"pts_time:(?<Time>-?\d+(\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex PictureStatRegex = new(@"lavfi\.signalstats\.(?<Key>SATAVG|YLOW|YAVG|YMAX)=(?<Value>-?\d+(\.\d+)?)", RegexOptions.Compiled);
    private static readonly string PictureSampleFilter =
        $",fps=1,scale=-2:{BlackDetectHeight},format=yuv420p,signalstats,"
        + "metadata=mode=print:key=lavfi.signalstats.SATAVG,"
        + "metadata=mode=print:key=lavfi.signalstats.YLOW,"
        + "metadata=mode=print:key=lavfi.signalstats.YAVG,"
        + "metadata=mode=print:key=lavfi.signalstats.YMAX";

    private readonly ILogger<FFmpegAnalyzerService> _logger;

    public FFmpegAnalyzerService(ILogger<FFmpegAnalyzerService> logger)
    {
        _logger = logger;
    }

    public async Task<MediaAnalysisResult> AnalyzeFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var result = new MediaAnalysisResult();
        await RunFFprobeAsync(filePath, result, cancellationToken);
        return result;
    }

    public async Task<IReadOnlyList<VideoStreamFacts>> ReadVideoStreamsAsync(string filePath, CancellationToken cancellationToken = default) =>
        ReadVideoStreams(await ProbeStreamsAsync(filePath, "v", cancellationToken));

    public async Task<IReadOnlyList<MediaStreamFacts>> ReadStreamFactsAsync(string filePath, CancellationToken cancellationToken = default) =>
        ReadStreamFacts(await ProbeStreamsAsync(filePath, null, cancellationToken));

    private async Task<string?> ProbeStreamsAsync(string filePath, string? selectStreams, CancellationToken cancellationToken)
    {
        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffprobe,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        processInfo.ArgumentList.Add("-v");
        processInfo.ArgumentList.Add("quiet");
        processInfo.ArgumentList.Add("-print_format");
        processInfo.ArgumentList.Add("json");
        if (selectStreams != null)
        {
            processInfo.ArgumentList.Add("-select_streams");
            processInfo.ArgumentList.Add(selectStreams);
        }
        processInfo.ArgumentList.Add("-show_streams");
        processInfo.ArgumentList.Add(filePath);

        try
        {
            using var process = Process.Start(processInfo);
            if (process == null) return null;

            var json = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitWithTimeoutAsync(VideoStreamProbeTimeout, _logger, cancellationToken);
            return json;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the streams of {FilePath}.", filePath);
            return null;
        }
    }

    internal static IReadOnlyList<MediaStreamFacts> ReadStreamFacts(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array) return [];

            var facts = new List<MediaStreamFacts>();
            foreach (var stream in streams.EnumerateArray())
            {
                if (!stream.TryGetProperty("index", out var indexProperty) || !indexProperty.TryGetInt32(out var index)) continue;
                facts.Add(new MediaStreamFacts(
                    index,
                    Text(stream, "codec_type") ?? "unknown",
                    Text(stream, "codec_name"),
                    Text(stream, "profile"),
                    stream.TryGetProperty("level", out var level) && level.ValueKind == JsonValueKind.Number && level.TryGetInt32(out var levelValue) && levelValue > 0 ? levelValue : null,
                    int.TryParse(Text(stream, "sample_rate"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sampleRate) && sampleRate > 0 ? sampleRate : null,
                    Text(stream, "channel_layout"),
                    StreamBitRate(stream)));
            }
            return facts;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;

    internal static long? VideoTrackBitrate(JsonElement stream, long? fileBitrate) =>
        StreamBitrates.Within(StreamBitRate(stream), fileBitrate);

    private static long? StreamBitRate(JsonElement stream)
    {
        if (long.TryParse(Text(stream, "bit_rate"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bitRate) && bitRate > 0) return bitRate;
        if (!stream.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Object) return null;

        foreach (var tag in tags.EnumerateObject())
        {
            if ((tag.Name.Equals("BPS", StringComparison.OrdinalIgnoreCase) || tag.Name.StartsWith("BPS-", StringComparison.OrdinalIgnoreCase))
                && tag.Value.ValueKind == JsonValueKind.String
                && long.TryParse(tag.Value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tagged) && tagged > 0)
            {
                return tagged;
            }
        }
        return null;
    }

    internal static IReadOnlyList<VideoStreamFacts> ReadVideoStreams(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array) return [];

            var roles = CoverImageStreams.Read(streams);
            var facts = new List<VideoStreamFacts>();
            foreach (var stream in streams.EnumerateArray())
            {
                var index = stream.TryGetProperty("index", out var indexProperty) ? indexProperty.GetInt32() : 0;
                if (roles.IsCoverImage(index)) continue;
                var geometry = VideoGeometry.Read(stream);
                facts.Add(new VideoStreamFacts(index, geometry.Width, geometry.Height, geometry.FrameRate, HdrClassifier.Classify(stream), HdrClassifier.DolbyVisionProfile(stream), SampleEntryTag.Read(stream), VideoGeometry.Rotation(stream)));
            }
            return facts;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public async Task<double?> ProbeMeanVolumeDbAsync(string filePath, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Probing mean volume for {FilePath}.", filePath);

        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffmpeg,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        processInfo.ArgumentList.Add("-i");
        processInfo.ArgumentList.Add(filePath);
        // Only decode the first few minutes: this pass exists solely to pick a
        // noise threshold from the audio's mean level, which a short head sample
        // represents fine — no need to decode the whole file's audio just for that.
        processInfo.ArgumentList.Add("-t");
        processInfo.ArgumentList.Add(MeanVolumeSampleSeconds.ToString(CultureInfo.InvariantCulture));
        processInfo.ArgumentList.Add("-af");
        processInfo.ArgumentList.Add("volumedetect");
        processInfo.ArgumentList.Add("-vn");
        processInfo.ArgumentList.Add("-sn");
        processInfo.ArgumentList.Add("-f");
        processInfo.ArgumentList.Add("null");
        processInfo.ArgumentList.Add("-");

        double? meanDb = null;

        using var process = new Process { StartInfo = processInfo };

        process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Data)) return;
            var match = MeanVolumeRegex.Match(e.Data);
            if (match.Success && double.TryParse(match.Groups["Db"].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var db))
            {
                meanDb = db;
            }
        };

        process.Start();
        process.BeginErrorReadLine();
        await process.WaitForExitWithTimeoutAsync(ProcessTimeout, _logger, cancellationToken);

        return meanDb;
    }

    public async Task<MediaAnalysisResult> AnalyzeSilenceDetectionsAsync(string filePath, SilenceDetectionParameters parameters, CancellationToken cancellationToken = default)
    {
        var result = new MediaAnalysisResult();
        var ignoreCoverImages = await CoverImageStreams.ProbeIgnoreArgumentsAsync(filePath, _logger, cancellationToken);
        await RunFFmpegSilenceAndBlackDetectionAsync(filePath, parameters, ignoreCoverImages, result, cancellationToken);
        return result;
    }

    public async Task<List<MediaChapter>> ReadChaptersAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var chapters = new List<MediaChapter>();

        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffprobe,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        processInfo.ArgumentList.Add("-v");
        processInfo.ArgumentList.Add("quiet");
        processInfo.ArgumentList.Add("-print_format");
        processInfo.ArgumentList.Add("json");
        processInfo.ArgumentList.Add("-show_chapters");
        processInfo.ArgumentList.Add(filePath);

        try
        {
            using var process = Process.Start(processInfo);
            if (process == null) return chapters;

            string jsonOutput = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitWithTimeoutAsync(ProcessTimeout, _logger, cancellationToken);

            if (string.IsNullOrWhiteSpace(jsonOutput)) return chapters;

            using var doc = JsonDocument.Parse(jsonOutput);
            if (!doc.RootElement.TryGetProperty("chapters", out var chaptersBlock)
                || chaptersBlock.ValueKind != JsonValueKind.Array)
            {
                return chapters;
            }

            foreach (var element in chaptersBlock.EnumerateArray())
            {
                if (!TryReadSeconds(element, "start_time", out var start)) continue;
                if (!TryReadSeconds(element, "end_time", out var end)) continue;

                string? title = null;
                if (element.TryGetProperty("tags", out var tags))
                {
                    title = GetTagValue(tags, "title");
                }

                chapters.Add(new MediaChapter
                {
                    Start = TimeSpan.FromSeconds(start),
                    End = TimeSpan.FromSeconds(end),
                    Title = title
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read chapters for {FilePath}; marker detection will fall back to silence/black.", filePath);
        }

        return chapters;
    }

    private static bool TryReadSeconds(JsonElement element, string propertyName, out double seconds)
    {
        seconds = 0;
        if (!element.TryGetProperty(propertyName, out var property)) return false;
        return double.TryParse(property.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds);
    }

    public async Task<IReadOnlyList<SubtitleCue>> ReadSubtitleCuesAsync(string filePath, string? externalFilePath, int streamIndex, double windowSeconds, CancellationToken cancellationToken = default)
    {
        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffmpeg,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in SubtitleCueArguments(filePath, externalFilePath, streamIndex, windowSeconds)) processInfo.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(processInfo);
            if (process == null) return [];

            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            if (!await process.WaitForExitWithTimeoutAsync(SubtitleCueReadTimeout, _logger, cancellationToken) || process.ExitCode != 0) return [];
            return WebVttCues.Parse(await output);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not read the subtitle lines of {FilePath}.", externalFilePath ?? filePath);
            return [];
        }
    }

    internal static IReadOnlyList<string> SubtitleCueArguments(string filePath, string? externalFilePath, int streamIndex, double windowSeconds)
    {
        var window = windowSeconds.ToString("0.###", CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(externalFilePath)
            ? ["-v", "error", "-i", filePath, "-map", $"0:{streamIndex.ToString(CultureInfo.InvariantCulture)}", "-t", window, "-f", "webvtt", "pipe:1"]
            : ["-v", "error", "-i", externalFilePath, "-map", "0:s:0", "-t", window, "-f", "webvtt", "pipe:1"];
    }

    public async Task<AudioFingerprintResult?> ExtractAudioFingerprintAsync(string filePath, double startSeconds, double lengthSeconds, string workingDirectory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(workingDirectory);
        var tempWav = Path.Combine(workingDirectory, $"fp_{Guid.NewGuid():N}.wav");

        try
        {
            if (!await ExtractAudioWindowAsync(filePath, startSeconds, lengthSeconds, tempWav, cancellationToken))
            {
                return null;
            }

            var points = await RunFpcalcAsync(tempWav, lengthSeconds, cancellationToken);
            if (points == null || points.Length == 0) return null;

            return new AudioFingerprintResult
            {
                Points = points,
                PointDurationSeconds = lengthSeconds / points.Length
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Audio fingerprint extraction failed for {FilePath}; intro falls back to silence/black.", filePath);
            return null;
        }
        finally
        {
            try
            {
                if (File.Exists(tempWav)) File.Delete(tempWav);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not delete temp fingerprint file {TempWav}.", tempWav);
            }
        }
    }

    private async Task<bool> ExtractAudioWindowAsync(string filePath, double startSeconds, double lengthSeconds, string outputWav, CancellationToken cancellationToken)
    {
        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffmpeg,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        processInfo.ArgumentList.Add("-y");
        processInfo.ArgumentList.Add("-ss");
        processInfo.ArgumentList.Add(startSeconds.ToString(CultureInfo.InvariantCulture));
        processInfo.ArgumentList.Add("-t");
        processInfo.ArgumentList.Add(lengthSeconds.ToString(CultureInfo.InvariantCulture));
        processInfo.ArgumentList.Add("-i");
        processInfo.ArgumentList.Add(filePath);
        processInfo.ArgumentList.Add("-vn");
        processInfo.ArgumentList.Add("-sn");
        // Chromaprint works on downmixed low-rate mono; this shrinks the decode and
        // makes fingerprints comparable regardless of the source's channel layout.
        processInfo.ArgumentList.Add("-ac");
        processInfo.ArgumentList.Add("1");
        processInfo.ArgumentList.Add("-ar");
        processInfo.ArgumentList.Add("11025");
        processInfo.ArgumentList.Add("-f");
        processInfo.ArgumentList.Add("wav");
        processInfo.ArgumentList.Add(outputWav);

        using var process = new Process { StartInfo = processInfo };
        process.ErrorDataReceived += (_, _) => { };
        process.Start();
        process.BeginErrorReadLine();
        var exitedCleanly = await process.WaitForExitWithTimeoutAsync(ProcessTimeout, _logger, cancellationToken);

        return exitedCleanly && process.ExitCode == 0 && File.Exists(outputWav);
    }

    private async Task<uint[]?> RunFpcalcAsync(string wavPath, double lengthSeconds, CancellationToken cancellationToken)
    {
        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Fpcalc,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        processInfo.ArgumentList.Add("-raw");
        processInfo.ArgumentList.Add("-json");
        // fpcalc fingerprints only the first 120s by default; raise the cap to the
        // whole extracted window.
        processInfo.ArgumentList.Add("-length");
        processInfo.ArgumentList.Add(Math.Ceiling(lengthSeconds + 1).ToString(CultureInfo.InvariantCulture));
        processInfo.ArgumentList.Add(wavPath);

        using var process = Process.Start(processInfo);
        if (process == null) return null;

        var json = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitWithTimeoutAsync(ProcessTimeout, _logger, cancellationToken);

        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(json)) return null;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("fingerprint", out var fingerprint) || fingerprint.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var points = new uint[fingerprint.GetArrayLength()];
        var index = 0;
        foreach (var element in fingerprint.EnumerateArray())
        {
            points[index++] = unchecked((uint)element.GetInt64());
        }
        return points;
    }

    private static (bool IsDefault, bool IsForced, bool IsHearingImpaired) ReadDisposition(JsonElement stream)
    {
        if (!stream.TryGetProperty("disposition", out var disposition)) return (false, false, false);

        return (
            disposition.TryGetProperty("default", out var isDefault) && isDefault.GetInt32() == 1,
            disposition.TryGetProperty("forced", out var isForced) && isForced.GetInt32() == 1,
            disposition.TryGetProperty("hearing_impaired", out var isHearingImpaired) && isHearingImpaired.GetInt32() == 1);
    }

    // Public for the same reason as Hdr10PlusJsonIndicatesDynamicMetadata: it is
    // pure JSON in, track out, and the disposition flags it reads are the part of
    // ffprobe's output most worth pinning down without a media file to hand.
    public static SubtitleTrackInfo ReadSubtitleTrack(JsonElement stream)
    {
        var disposition = ReadDisposition(stream);

        var track = new SubtitleTrackInfo
        {
            StreamIndex = stream.TryGetProperty("index", out var index) ? index.GetInt32() : 0,
            Codec = stream.TryGetProperty("codec_name", out var codec) ? codec.GetString() : null,
            IsDefault = disposition.IsDefault,
            IsForced = disposition.IsForced,
            IsHearingImpaired = disposition.IsHearingImpaired
        };

        if (stream.TryGetProperty("tags", out var tags))
        {
            track.Language = GetTagValue(tags, "language");
            track.Title = GetTagValue(tags, "title");
        }

        if (!track.IsHearingImpaired) track.IsHearingImpaired = SubtitleTraits.TitleSuggestsHearingImpaired(track.Title);

        return track;
    }

    private static string? GetTagValue(JsonElement tags, string keyToFind)
    {
        if (tags.ValueKind != JsonValueKind.Object) return null;

        string? foundValue = null;

        foreach (var tag in tags.EnumerateObject())
        {
            if (tag.Name.Equals(keyToFind, StringComparison.OrdinalIgnoreCase))
            {
                foundValue = tag.Value.GetString()?.Trim('"');
                break;
            }
        }

        if (foundValue == null)
        {
            foreach (var tag in tags.EnumerateObject())
            {
                if (tag.Name.StartsWith(keyToFind, StringComparison.OrdinalIgnoreCase))
                {
                    foundValue = tag.Value.GetString()?.Trim('"');
                    break;
                }
            }
        }

        if (foundValue == "eng")
            foundValue = "English";

        if (!string.IsNullOrWhiteSpace(foundValue))
        {
            return char.ToUpper(foundValue[0]) + foundValue.Substring(1);
        }

        return foundValue;
    }

    private async Task RunFFprobeAsync(string filePath, MediaAnalysisResult result, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Extracting technical metadata via FFprobe for {FilePath}.", filePath);

        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffprobe,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        processInfo.ArgumentList.Add("-v");
        processInfo.ArgumentList.Add("quiet");
        processInfo.ArgumentList.Add("-print_format");
        processInfo.ArgumentList.Add("json");
        processInfo.ArgumentList.Add("-show_streams");
        processInfo.ArgumentList.Add("-show_format");
        processInfo.ArgumentList.Add(filePath);

        try
        {
            using var process = Process.Start(processInfo);
            if (process == null) throw new InvalidOperationException("Failed to start FFprobe process.");

            string jsonOutput = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitWithTimeoutAsync(ProcessTimeout, _logger, cancellationToken);

            if (string.IsNullOrWhiteSpace(jsonOutput)) return;

            using var doc = JsonDocument.Parse(jsonOutput);
            var root = doc.RootElement;

            if (root.TryGetProperty("format", out var formatBlock))
            {
                if (formatBlock.TryGetProperty("bit_rate", out var brProp) && long.TryParse(brProp.GetString(), out var br))
                    result.OverallBitrate = br;

                if (formatBlock.TryGetProperty("size", out var sizeProp) && long.TryParse(sizeProp.GetString(), out var size))
                    result.FileSizeBytes = size;

                if (formatBlock.TryGetProperty("duration", out var durProp) &&
                    double.TryParse(durProp.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double durationSeconds))
                {
                    result.Duration = TimeSpan.FromSeconds(durationSeconds);
                }
            }

            if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
            {
                var videoStreams = CoverImageStreams.Read(streams);
                foreach (var stream in streams.EnumerateArray())
                {
                    var codecType = stream.TryGetProperty("codec_type", out var ct) ? ct.GetString() : "";
                    var index = stream.TryGetProperty("index", out var idx) ? idx.GetInt32() : 0;
                    if (codecType == "video" && videoStreams.IsCoverImage(index)) continue;

                    var (isDefault, isForced, _) = ReadDisposition(stream);

                    if (codecType == "video")
                    {
                        var videoTrack = new VideoTrackInfo
                        {
                            StreamIndex = index,
                            Codec = stream.TryGetProperty("codec_name", out var cn) ? cn.GetString() : null,
                            Profile = stream.TryGetProperty("profile", out var p) ? p.GetString() : null,
                            IsDefault = isDefault
                        };

                        if (stream.TryGetProperty("bits_per_raw_sample", out var bprs) && int.TryParse(bprs.GetString(), out var bd)) videoTrack.BitDepth = bd;
                        else if (videoTrack.Profile != null && videoTrack.Profile.Contains("10")) videoTrack.BitDepth = 10;
                        else if (stream.TryGetProperty("pix_fmt", out var pixFmtProp))
                        {
                            var pixFmt = pixFmtProp.GetString() ?? "";
                            if (pixFmt.Contains("p10") || pixFmt.Contains("10le")) videoTrack.BitDepth = 10;
                            else if (pixFmt.Contains("p12") || pixFmt.Contains("12le")) videoTrack.BitDepth = 12;
                            else videoTrack.BitDepth = 8;
                        }

                        videoTrack.HdrType = HdrClassifier.Classify(stream);
                        videoTrack.DolbyVisionProfile = HdrClassifier.DolbyVisionProfile(stream);
                        videoTrack.CodecTag = SampleEntryTag.Read(stream) ?? string.Empty;
                        var geometry = VideoGeometry.Read(stream);
                        videoTrack.Width = geometry.Width;
                        videoTrack.Height = geometry.Height;
                        videoTrack.Rotation = VideoGeometry.Rotation(stream);
                        videoTrack.FrameRate = geometry.FrameRate;

                        videoTrack.Bitrate = VideoTrackBitrate(stream, result.OverallBitrate);

                        result.VideoTracks.Add(videoTrack);
                    }
                    else if (codecType == "audio")
                    {
                        var audioTrack = new AudioTrackInfo
                        {
                            StreamIndex = index,
                            Codec = stream.TryGetProperty("codec_name", out var acn) ? acn.GetString()?.ToUpperInvariant() : null,
                            Channels = stream.TryGetProperty("channels", out var ch) ? ch.GetInt32() : (int?)null,
                            IsDefault = isDefault
                        };

                        if (stream.TryGetProperty("tags", out var tags))
                        {
                            audioTrack.Language = GetTagValue(tags, "language");
                            audioTrack.Title = GetTagValue(tags, "title");
                        }

                        result.AudioTracks.Add(audioTrack);
                    }
                    else if (codecType == "subtitle")
                    {
                        result.SubtitleTracks.Add(ReadSubtitleTrack(stream));
                    }
                }
            }

            await UpgradeHdr10PlusAsync(filePath, result, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "FFprobe analysis failed for {FilePath}.", filePath);
            throw;
        }
    }

    private async Task UpgradeHdr10PlusAsync(string filePath, MediaAnalysisResult result, CancellationToken cancellationToken = default)
    {
        var hdr10Tracks = result.VideoTracks
            .Where(t => t.HdrType == "HDR10" || t.HdrType == "DoVi/HDR10")
            .ToList();

        if (hdr10Tracks.Count == 0) return;
        if (!await HasHdr10PlusMetadataAsync(filePath, hdr10Tracks[0].StreamIndex, cancellationToken)) return;

        foreach (var track in hdr10Tracks)
        {
            track.HdrType = track.HdrType == "DoVi/HDR10" ? "DoVi/HDR10Plus" : "HDR10Plus";
        }
    }

    private async Task<bool> HasHdr10PlusMetadataAsync(string filePath, int streamIndex, CancellationToken cancellationToken = default)
    {
        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffprobe,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        processInfo.ArgumentList.Add("-v");
        processInfo.ArgumentList.Add("quiet");
        processInfo.ArgumentList.Add("-print_format");
        processInfo.ArgumentList.Add("json");
        processInfo.ArgumentList.Add("-select_streams");
        processInfo.ArgumentList.Add(streamIndex.ToString(CultureInfo.InvariantCulture));
        processInfo.ArgumentList.Add("-read_intervals");
        processInfo.ArgumentList.Add("%+#5");
        processInfo.ArgumentList.Add("-show_frames");
        processInfo.ArgumentList.Add("-show_entries");
        processInfo.ArgumentList.Add("frame=side_data_list");
        processInfo.ArgumentList.Add(filePath);

        try
        {
            using var process = Process.Start(processInfo);
            if (process == null) return false;

            string jsonOutput = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitWithTimeoutAsync(ProcessTimeout, _logger, cancellationToken);

            return Hdr10PlusJsonIndicatesDynamicMetadata(jsonOutput);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "HDR10+ frame probe failed for {FilePath}; leaving it as HDR10.", filePath);
            return false;
        }
    }

    internal static bool Hdr10PlusJsonIndicatesDynamicMetadata(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("frames", out var frames) || frames.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (var frame in frames.EnumerateArray())
            {
                if (!frame.TryGetProperty("side_data_list", out var list) || list.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var sideData in list.EnumerateArray())
                {
                    if (!sideData.TryGetProperty("side_data_type", out var typeProp)) continue;

                    var type = typeProp.GetString()?.ToLowerInvariant() ?? string.Empty;
                    if (type.Contains("2094") || type.Contains("hdr10+") || type.Contains("dynamic metadata"))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task RunFFmpegSilenceAndBlackDetectionAsync(string filePath, SilenceDetectionParameters parameters, IReadOnlyList<string> ignoreCoverImages, MediaAnalysisResult result, CancellationToken cancellationToken = default)
    {
        // blackdetect forces a full-frame video decode. The marker assembler only
        // reads gaps from the head (intro/recap) and tail (credits), so when those
        // windows are supplied, decode just [0, headEnd] and [tailStart, end] and
        // skip the middle. Both windows must be set (and disjoint) or we fall back
        // to a single full-file pass.
        if (parameters.HeadWindowEndSeconds is double headEnd &&
            parameters.TailWindowStartSeconds is double tailStart &&
            tailStart > headEnd)
        {
            _logger.LogInformation(
                "Running windowed silence+black detection on {FilePath} ({Head}, {Tail}; threshold {Threshold} dB / {SilenceMin}s, black {BlackMin}s).",
                filePath,
                parameters.SkipHeadWindow ? "head skipped" : $"head 0–{headEnd}s",
                parameters.SkipTailWindow ? "tail skipped" : $"tail {tailStart}s–end",
                parameters.NoiseThresholdDb, parameters.MinSilenceDurationSec, parameters.MinBlackFrameDurationSec);

            var tail = parameters.SkipTailWindow
                ? (Silence: new List<DetectedInterval>(), Black: new List<DetectedInterval>(), Pictures: new List<PictureSample>())
                : await RunDetectionPassAsync(filePath, parameters, ignoreCoverImages, seekSeconds: tailStart, limitSeconds: null, samplePicture: true, cancellationToken);
            result.PictureSamples = tail.Pictures;

            if (parameters.SkipHeadWindow)
            {
                result.SilenceIntervals = tail.Silence;
                result.BlackIntervals = tail.Black;
            }
            else
            {
                var head = await RunDetectionPassAsync(filePath, parameters, ignoreCoverImages, seekSeconds: null, limitSeconds: headEnd, samplePicture: false, cancellationToken);
                result.SilenceIntervals = head.Silence.Concat(tail.Silence).ToList();
                result.BlackIntervals = head.Black.Concat(tail.Black).ToList();
            }
        }
        else
        {
            _logger.LogInformation(
                "Running full-file silence+black detection on {FilePath} (threshold {Threshold} dB / {SilenceMin}s, black {BlackMin}s).",
                filePath, parameters.NoiseThresholdDb, parameters.MinSilenceDurationSec, parameters.MinBlackFrameDurationSec);

            var full = await RunDetectionPassAsync(filePath, parameters, ignoreCoverImages, seekSeconds: null, limitSeconds: null, samplePicture: true, cancellationToken);
            result.SilenceIntervals = full.Silence;
            result.BlackIntervals = full.Black;
            result.PictureSamples = full.Pictures;
        }

        _logger.LogInformation(
            "Detection complete: {SilenceCount} silence interval(s), {BlackCount} black interval(s), {PictureCount} picture sample(s).",
            result.SilenceIntervals.Count, result.BlackIntervals.Count, result.PictureSamples.Count);
    }

    // Runs one ffmpeg silence+black pass over an optional [seekSeconds, +limitSeconds]
    // slice and returns the zipped intervals with absolute timestamps. Input seeking
    // (-ss before -i) is what actually skips the decode; -copyts keeps the reported
    // times on the file's own timeline.
    private async Task<(List<DetectedInterval> Silence, List<DetectedInterval> Black, List<PictureSample> Pictures)> RunDetectionPassAsync(
        string filePath, SilenceDetectionParameters parameters, IReadOnlyList<string> ignoreCoverImages, double? seekSeconds, double? limitSeconds, bool samplePicture, CancellationToken cancellationToken)
    {
        var (ok, result) = await RunDetectionProcessAsync(filePath, parameters, ignoreCoverImages, seekSeconds, limitSeconds, parameters.HardwareDecoder, samplePicture, cancellationToken);

        if (!ok && parameters.HardwareDecoder is not null && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Hardware-accelerated detection pass failed for {Input}; retrying in software.", filePath);
            (_, result) = await RunDetectionProcessAsync(filePath, parameters, ignoreCoverImages, seekSeconds, limitSeconds, hardware: null, samplePicture, cancellationToken);
        }

        return result;
    }

    private async Task<(bool Ok, (List<DetectedInterval> Silence, List<DetectedInterval> Black, List<PictureSample> Pictures) Result)> RunDetectionProcessAsync(
        string filePath, SilenceDetectionParameters parameters, IReadOnlyList<string> ignoreCoverImages, double? seekSeconds, double? limitSeconds, HardwareAccelerator? hardware, bool samplePicture, CancellationToken cancellationToken)
    {
        var silenceStarts = new List<double>();
        var silenceEnds = new List<double>();
        var blackStarts = new List<double>();
        var blackEnds = new List<double>();
        var pictureReadings = new SortedDictionary<double, Dictionary<string, double>>();
        double? pictureTime = null;

        var noiseArg = parameters.NoiseThresholdDb.ToString(CultureInfo.InvariantCulture);
        var silenceMin = parameters.MinSilenceDurationSec.ToString(CultureInfo.InvariantCulture);
        var blackMin = parameters.MinBlackFrameDurationSec.ToString(CultureInfo.InvariantCulture);

        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffmpeg,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (hardware is not null)
        {
            foreach (var argument in HardwareArguments.InitAndDecode(hardware, keepFramesOnGpu: true))
            {
                processInfo.ArgumentList.Add(argument);
            }
        }
        if (seekSeconds.HasValue)
        {
            processInfo.ArgumentList.Add("-ss");
            processInfo.ArgumentList.Add(seekSeconds.Value.ToString(CultureInfo.InvariantCulture));
            processInfo.ArgumentList.Add("-copyts");
        }
        foreach (var argument in ignoreCoverImages)
        {
            processInfo.ArgumentList.Add(argument);
        }
        processInfo.ArgumentList.Add("-i");
        processInfo.ArgumentList.Add(filePath);
        if (limitSeconds.HasValue)
        {
            processInfo.ArgumentList.Add("-t");
            processInfo.ArgumentList.Add(limitSeconds.Value.ToString(CultureInfo.InvariantCulture));
        }
        processInfo.ArgumentList.Add("-af");
        processInfo.ArgumentList.Add($"silencedetect=noise={noiseArg}dB:d={silenceMin}");
        var blackFilter = $"blackdetect=d={blackMin}:pix_th=0.10" + (samplePicture ? PictureSampleFilter : "");
        processInfo.ArgumentList.Add("-vf");
        processInfo.ArgumentList.Add(hardware is not null
            ? $"{HardwareArguments.DownloadScaled(hardware, BlackDetectHeight)},{blackFilter}"
            : blackFilter);
        processInfo.ArgumentList.Add("-f");
        processInfo.ArgumentList.Add("null");
        processInfo.ArgumentList.Add("-");

        using var process = new Process { StartInfo = processInfo };

        process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Data)) return;

            var sStart = SilenceStartRegex.Match(e.Data);
            if (sStart.Success && double.TryParse(sStart.Groups["Time"].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var sStartSec))
                silenceStarts.Add(Math.Max(0, sStartSec));

            var sEnd = SilenceEndRegex.Match(e.Data);
            if (sEnd.Success && double.TryParse(sEnd.Groups["Time"].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var sEndSec))
                silenceEnds.Add(Math.Max(0, sEndSec));

            var bStart = BlackStartRegex.Match(e.Data);
            if (bStart.Success && double.TryParse(bStart.Groups["Time"].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var bStartSec))
                blackStarts.Add(Math.Max(0, bStartSec));

            var bEnd = BlackEndRegex.Match(e.Data);
            if (bEnd.Success && double.TryParse(bEnd.Groups["Time"].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var bEndSec))
                blackEnds.Add(Math.Max(0, bEndSec));

            if (samplePicture) ReadPictureLine(e.Data, pictureReadings, ref pictureTime);
        };

        process.Start();
        process.BeginErrorReadLine();
        var exited = await process.WaitForExitWithTimeoutAsync(ProcessTimeout, _logger, cancellationToken);
        var ok = exited && process.ExitCode == 0;

        return (ok, (ZipIntervals(silenceStarts, silenceEnds), ZipIntervals(blackStarts, blackEnds), ToPictureSamples(pictureReadings)));
    }

    internal static void ReadPictureLine(string line, SortedDictionary<double, Dictionary<string, double>> readings, ref double? frameTime)
    {
        var frame = PictureFrameRegex.Match(line);
        if (frame.Success && double.TryParse(frame.Groups["Time"].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var frameSec))
        {
            frameTime = frameSec;
            return;
        }

        var stat = PictureStatRegex.Match(line);
        if (!stat.Success || frameTime is not double time) return;
        if (!double.TryParse(stat.Groups["Value"].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)) return;

        if (!readings.TryGetValue(time, out var reading))
        {
            reading = new Dictionary<string, double>();
            readings[time] = reading;
        }
        reading[stat.Groups["Key"].Value] = value;
    }

    internal static List<PictureSample> ToPictureSamples(SortedDictionary<double, Dictionary<string, double>> readings)
    {
        var samples = new List<PictureSample>();
        foreach (var (time, reading) in readings)
        {
            if (!reading.TryGetValue("SATAVG", out var saturation)
                || !reading.TryGetValue("YLOW", out var lowLuma)
                || !reading.TryGetValue("YAVG", out var meanLuma)
                || !reading.TryGetValue("YMAX", out var peakLuma))
            {
                continue;
            }

            samples.Add(new PictureSample
            {
                Time = TimeSpan.FromSeconds(Math.Max(0, time)),
                Saturation = saturation,
                LowLuma = lowLuma,
                MeanLuma = meanLuma,
                PeakLuma = peakLuma
            });
        }
        return samples;
    }

    private static List<DetectedInterval> ZipIntervals(List<double> starts, List<double> ends)
    {
        var intervals = new List<DetectedInterval>();
        var count = Math.Min(starts.Count, ends.Count);
        for (var i = 0; i < count; i++)
        {
            if (ends[i] <= starts[i]) continue;
            intervals.Add(new DetectedInterval
            {
                Start = TimeSpan.FromSeconds(starts[i]),
                End = TimeSpan.FromSeconds(ends[i])
            });
        }
        return intervals;
    }
}
