namespace Vora.Transcoding;

internal static class TargetBitrate
{
    public const double Headroom = 0.85;

    public static int FromCap(int maxKbps) => (int)Math.Round(maxKbps * Headroom);
}
