using Vora.Application.Media;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Tests.Scanner;

public class TrackFileTagTests
{
    private static Track NewTrack() => new()
    {
        Title = "Circus",
        SortTitle = "Circus",
        OriginalTitle = "Circus",
        TrackNumber = 1,
        Artist = "Britney Spears",
        Isrc = "USJI10800160",
        ContentRating = "Explicit",
        ContentRatingProvider = "deezer",
    };

    private static MediaIngestionService.TrackFileTags Tags(string title = "Circus", int number = 1, string? artist = "Britney Spears", string? isrc = "USJI10800160", string? rating = null) =>
        new(title, number, null, 192, "flac", 44100, 900, rating, artist, isrc, null);

    [Fact]
    public void A_new_title_from_the_file_replaces_one_nobody_edited()
    {
        var track = NewTrack();

        MediaIngestionService.ApplyFileTags(track, Tags(title: "Circus (Remastered)", number: 2)).Should().BeTrue();

        track.Title.Should().Be("Circus (Remastered)");
        track.SortTitle.Should().Be("Circus (Remastered)");
        track.OriginalTitle.Should().Be("Circus (Remastered)");
        track.TrackNumber.Should().Be(2);
        track.AudioCodec.Should().Be("flac");
    }

    [Fact]
    public void A_title_edited_by_hand_stays_and_locked_fields_are_left_alone()
    {
        var track = NewTrack();
        track.Title = "Circus (my edit)";
        track.LockedFields = [nameof(Track.TrackNumber), nameof(Track.Artist)];

        MediaIngestionService.ApplyFileTags(track, Tags(title: "Circus (Remastered)", number: 5, artist: "Someone Else"));

        track.Title.Should().Be("Circus (my edit)");
        track.OriginalTitle.Should().Be("Circus (Remastered)");
        track.TrackNumber.Should().Be(1);
        track.Artist.Should().Be("Britney Spears");
    }

    [Fact]
    public void A_new_isrc_drops_what_a_provider_said_about_the_old_recording()
    {
        var track = NewTrack();

        MediaIngestionService.ApplyFileTags(track, Tags(isrc: "GBAYE0601498"));

        track.Isrc.Should().Be("GBAYE0601498");
        track.ContentRating.Should().BeNull();
        track.ContentRatingProvider.Should().BeNull();
    }

    [Fact]
    public void The_same_tags_change_nothing()
    {
        var track = NewTrack();
        MediaIngestionService.ApplyFileTags(track, Tags());

        MediaIngestionService.ApplyFileTags(track, Tags()).Should().BeFalse();
    }
}
