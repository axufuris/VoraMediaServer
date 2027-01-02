namespace Vora.Application.Analysis.Results;

public class MediaAnalysisResult
{
    public TimeSpan? Duration { get; set; }
    public long? FileSizeBytes { get; set; }
    public long? OverallBitrate { get; set; }

    public List<DetectedInterval> SilenceIntervals { get; set; } = new();
    public List<DetectedInterval> BlackIntervals { get; set; } = new();
    public List<PictureSample> PictureSamples { get; set; } = new();

    public List<AudioTrackInfo> AudioTracks { get; set; } = new();

    public List<VideoTrackInfo> VideoTracks { get; set; } = new();
    public List<SubtitleTrackInfo> SubtitleTracks { get; set; } = new();
}

public class DetectedInterval
{
    public TimeSpan Start { get; set; }
    public TimeSpan End { get; set; }
    public TimeSpan Duration => End - Start;
}

public class PictureSample
{
    public TimeSpan Time { get; init; }
    public double Saturation { get; init; }
    public double LowLuma { get; init; }
    public double MeanLuma { get; init; }
    public double PeakLuma { get; init; }
}

public class AudioTrackInfo
{
    public int StreamIndex { get; set; }
    public string? Codec { get; set; }
    public string? Language { get; set; }
    public int? Channels { get; set; }
    public string? Title { get; set; }
    public bool IsDefault { get; set; }
}

public class VideoTrackInfo
{
    public int StreamIndex { get; set; }
    public string? Codec { get; set; }
    public string? CodecTag { get; set; }
    public string? Profile { get; set; }
    public string? HdrType { get; set; }
    public int? DolbyVisionProfile { get; set; }
    public int? BitDepth { get; set; }
    public long? Bitrate { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public int? Rotation { get; set; }
    public double? FrameRate { get; set; }
    public bool IsDefault { get; set; }
}

public sealed record VideoStreamFacts(int StreamIndex, int? Width, int? Height, double? FrameRate, string? HdrType, int? DolbyVisionProfile = null, string? CodecTag = null, int? Rotation = null);

public sealed record MediaStreamFacts(int StreamIndex, string Kind, string? Codec, string? Profile, int? Level, int? SampleRate, string? ChannelLayout, long? BitRate);

public class SubtitleTrackInfo
{
    public int StreamIndex { get; set; }
    public string? Codec { get; set; }
    public string? Language { get; set; }
    public string? Title { get; set; }
    public bool IsDefault { get; set; }
    public bool IsForced { get; set; }
    public bool IsHearingImpaired { get; set; }
}
