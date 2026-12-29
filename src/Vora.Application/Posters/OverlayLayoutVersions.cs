namespace Vora.Application.Posters;

public static class OverlayLayoutVersions
{
    public const int TagRulesPerDrawing = 100;

    public static int Of(int drawingVersion, int tagRulesVersion) => drawingVersion * TagRulesPerDrawing + tagRulesVersion;

    public static int DrawingOf(int layoutVersion) =>
        layoutVersion < TagRulesPerDrawing ? layoutVersion : layoutVersion / TagRulesPerDrawing;
}
