namespace Vora.Application.Streaming;

public readonly record struct FrameSize(int Width, int Height)
{
    public long Pixels => (long)Width * Height;
}
