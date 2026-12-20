using Vora.Application.Thumbnails;

namespace Vora.Application.Tests.Thumbnails;

public class SpriteSheetsTests
{
    [Theory]
    [InlineData(270, 10, 160, 90, 10, 29, 1)]
    [InlineData(720, 10, 160, 90, 10, 29, 3)]
    [InlineData(720, 10, 320, 180, 10, 7, 11)]
    [InlineData(5000, 10, 160, 90, 10, 29, 18)]
    [InlineData(100, 20, 1280, 720, 12, 1, 9)]
    public void A_sheet_holds_about_four_million_pixels_and_never_passes_the_WebP_limit(int tiles, int columns, int width, int height, int expectedColumns, int expectedRowsPerSheet, int expectedSheets)
    {
        var sheets = SpriteSheets.For(tiles, columns, width, height);

        sheets.Columns.Should().Be(expectedColumns);
        sheets.RowsPerSheet.Should().Be(expectedRowsPerSheet);
        sheets.Count.Should().Be(expectedSheets);
        sheets.SheetWidth.Should().BeLessThanOrEqualTo(SpriteSheets.WebpMaxSide);
        Enumerable.Range(0, sheets.Count).Sum(sheets.RowsOf).Should().Be(sheets.Rows);
        sheets.HeightOf(sheets.Count - 1).Should().BeGreaterThan(0);
    }

    [Fact]
    public void The_whole_sprite_fits_WebP_only_while_its_rows_do()
    {
        SpriteSheets.For(1820, 10, 160, 90).FitsOneWebp.Should().BeTrue();
        SpriteSheets.For(1830, 10, 160, 90).FitsOneWebp.Should().BeFalse();
    }

    [Fact]
    public void The_whole_vtt_places_every_tile_on_the_one_sprite_as_released_clients_read_it()
    {
        var vtt = SpriteSheets.For(720, 10, 160, 90).WholeVtt(10);

        vtt.Should().StartWith("WEBVTT\n\n00:00:00.000 --> 00:00:10.000\nsprite.webp#xywh=0,0,160,90\n\n");
        vtt.Should().Contain("01:59:50.000 --> 02:00:00.000\nsprite.webp#xywh=1440,6390,160,90\n");
    }

    [Fact]
    public void The_sheets_vtt_names_each_tile_s_sheet_and_its_place_on_that_sheet()
    {
        var vtt = SpriteSheets.For(720, 10, 160, 90).SheetsVtt(10);

        vtt.Should().StartWith("WEBVTT\n\n00:00:00.000 --> 00:00:10.000\nthumbnails.jpg?sheet=0#xywh=0,0,160,90\n\n");
        vtt.Should().Contain("00:48:10.000 --> 00:48:20.000\nthumbnails.jpg?sheet=0#xywh=1440,2520,160,90\n");
        vtt.Should().Contain("00:48:20.000 --> 00:48:30.000\nthumbnails.jpg?sheet=1#xywh=0,0,160,90\n");
        vtt.Should().Contain("01:59:50.000 --> 02:00:00.000\nthumbnails.jpg?sheet=2#xywh=1440,1170,160,90\n");
    }

    [Theory]
    [InlineData(2, 100)]
    [InlineData(9, 76)]
    [InlineData(31, 0)]
    public void The_quality_setting_maps_onto_WebP_quality(int qscale, int webp)
    {
        SpriteSheets.WebpQuality(qscale).Should().Be(webp);
    }
}
