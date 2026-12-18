using System.Globalization;
using System.Text;

namespace Vora.Application.Thumbnails;

public sealed record SpriteSheets(int Tiles, int Columns, int TileWidth, int TileHeight)
{
    public const int WebpMaxSide = 16383;
    public const int MaxSheetPixels = 2048 * 2048;
    public const string WholeSpriteName = "sprite.webp";
    public const string SheetAddress = "thumbnails.jpg?sheet=";

    public static SpriteSheets For(int tiles, int columns, int tileWidth, int tileHeight)
    {
        if (tileWidth <= 0 || tileHeight <= 0) throw new ArgumentOutOfRangeException(nameof(tileWidth), "A thumbnail needs a width and a height.");
        return new SpriteSheets(Math.Max(1, tiles), Math.Clamp(columns, 1, Math.Max(1, WebpMaxSide / tileWidth)), tileWidth, tileHeight);
    }

    public static int WebpQuality(int qscale) => Math.Clamp((int)Math.Round((31 - Math.Clamp(qscale, 2, 31)) / 29.0 * 100), 0, 100);

    public int Rows => Ceiling(Tiles, Columns);

    public int RowsPerSheet => Math.Clamp(MaxSheetPixels / (Columns * TileWidth * TileHeight), 1, Math.Max(1, WebpMaxSide / TileHeight));

    public int Count => Ceiling(Rows, RowsPerSheet);

    public int SheetWidth => Columns * TileWidth;

    public int RowsOf(int sheet) => Math.Min(RowsPerSheet, Rows - sheet * RowsPerSheet);

    public int HeightOf(int sheet) => RowsOf(sheet) * TileHeight;

    public bool FitsOneWebp => Rows * TileHeight <= WebpMaxSide;

    public string WholeVtt(int intervalSeconds) =>
        Vtt(intervalSeconds, tile => (WholeSpriteName, tile % Columns * TileWidth, tile / Columns * TileHeight));

    public string SheetsVtt(int intervalSeconds) =>
        Vtt(intervalSeconds, tile =>
        {
            var row = tile / Columns;
            var sheet = row / RowsPerSheet;
            return (SheetAddress + sheet.ToString(CultureInfo.InvariantCulture), tile % Columns * TileWidth, (row - sheet * RowsPerSheet) * TileHeight);
        });

    private string Vtt(int intervalSeconds, Func<int, (string Image, int X, int Y)> place)
    {
        var vtt = new StringBuilder("WEBVTT\n\n");
        for (var tile = 0; tile < Tiles; tile++)
        {
            var (image, x, y) = place(tile);
            vtt.Append(CultureInfo.InvariantCulture, $"{CueTime(tile * intervalSeconds)} --> {CueTime((tile + 1) * intervalSeconds)}\n");
            vtt.Append(CultureInfo.InvariantCulture, $"{image}#xywh={x},{y},{TileWidth},{TileHeight}\n\n");
        }
        return vtt.ToString();
    }

    private static string CueTime(int totalSeconds)
    {
        var time = TimeSpan.FromSeconds(totalSeconds);
        return string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours:D2}:{time.Minutes:D2}:{time.Seconds:D2}.000");
    }

    private static int Ceiling(int value, int divisor) => (value + divisor - 1) / divisor;
}
