using Vora.Application.Streaming;

namespace Vora.Transcoding;

internal static class FrameFit
{
    public const int MaxEncoderDimension = 4096;
    public static readonly FrameSize HdrDownscaleBox = new(1920, 1080);

    public static FrameSize FitForHdr(FrameSize size) =>
        Fit(size, size.Height > size.Width ? new FrameSize(HdrDownscaleBox.Height, HdrDownscaleBox.Width) : HdrDownscaleBox);

    public static FrameSize Fit(FrameSize source, FrameSize box)
    {
        var maxWidth = Math.Min(box.Width, MaxEncoderDimension);
        var maxHeight = Math.Min(box.Height, MaxEncoderDimension);
        if (source.Width <= maxWidth && source.Height <= maxHeight) return source;

        var scale = Math.Min((double)maxWidth / source.Width, (double)maxHeight / source.Height);
        var width = Math.Min(maxWidth, (int)Math.Round(source.Width * scale));
        var height = Math.Min(maxHeight, (int)Math.Round(source.Height * scale));
        return new FrameSize(Math.Max(2, width / 2 * 2), Math.Max(2, height / 2 * 2));
    }
}
