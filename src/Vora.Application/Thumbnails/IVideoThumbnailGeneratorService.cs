using Vora.Application.Settings;

namespace Vora.Application.Thumbnails;

public class VideoThumbnailGenerationParameters
{
    public required string InputPath { get; init; }
    public int IntervalSeconds { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int JpegQuality { get; init; }
    public int SpriteColumns { get; init; }

    public HardwareAccelerator? HardwareDecoder { get; init; }
}

public class VideoThumbnailGenerationResult
{
    public int SpriteCount { get; init; }
    public int SpriteColumns { get; init; }
    public int Sheets { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int IntervalSeconds { get; init; }
    public TimeSpan SourceDuration { get; init; }
}

public interface IVideoThumbnailGeneratorService
{
    Task<TimeSpan?> ProbeDurationAsync(string inputPath, CancellationToken cancellationToken = default);

    Task<VideoThumbnailGenerationResult> GenerateAsync(
        VideoThumbnailGenerationParameters parameters,
        string partDirectory,
        CancellationToken cancellationToken = default);

    Task SplitSpriteAsync(string spritePath, SpriteSheets layout, int quality, string partDirectory, CancellationToken cancellationToken = default);

    Task<byte[]?> StitchSheetsAsync(IReadOnlyList<string> sheetPaths, int quality, CancellationToken cancellationToken = default);

    // Grabs a single full-frame JPEG from the video at the given offset (used as
    // a fallback still for episodes that have no artwork). Returns true on success.
    Task<bool> ExtractFrameAsync(string inputPath, TimeSpan at, string outputPath, CancellationToken cancellationToken = default);
}
