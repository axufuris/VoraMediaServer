using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Vora.Application.Integrations;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Integrations;

public class OutgoingWebhookPayloadsTests
{
    private static OutgoingWebhookEnvelope Envelope(string eventName, object data, ApiMediaVM? media = null) => new()
    {
        Event = eventName,
        Id = Guid.Parse("11111111-2222-3333-4444-555555555555"),
        OccurredAt = new DateTime(2026, 12, 28, 20, 15, 0, DateTimeKind.Utc),
        Server = new OutgoingWebhookServer("server-1", "Living Room Vora", "1.7.0"),
        Media = media,
        Data = data
    };

    private static readonly ApiMediaVM Episode = new()
    {
        Id = Guid.NewGuid(),
        Type = ApiMediaType.Episode,
        Title = "Pilot",
        ShowTitle = "Brooklyn Nine-Nine",
        SeasonNumber = 1,
        EpisodeNumber = 1,
        LibraryName = "TV Shows",
        Ids = new() { TmdbId = "1234", ImdbId = "tt0000001" }
    };

    [Fact]
    public void The_signature_is_an_hmac_of_the_timestamp_and_the_body()
    {
        const string secret = "s3cret";
        const string body = "{\"event\":\"test\"}";

        var signature = OutgoingWebhookPayloads.Signature(secret, 1_798_000_000, body);

        var expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes("1798000000." + body)));
        signature.Should().Be("sha256=" + expected);
        OutgoingWebhookPayloads.Signature(secret, 1_798_000_001, body).Should().NotBe(signature);
    }

    [Fact]
    public void The_json_body_carries_the_event_the_media_with_its_ids_and_the_event_s_own_data()
    {
        var data = new PlaybackEventData(Guid.NewGuid(), "video", Guid.NewGuid(), "Andy", "Andy", "Vora Android", "Shield", "192.168.0.20", "DirectPlay", 61.5, 1320);

        var body = OutgoingWebhookPayloads.Body(OutgoingWebhookFormat.Json, Envelope(OutgoingWebhookEvents.PlaybackStarted, data, Episode));

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        root.GetProperty("event").GetString().Should().Be("playback.started");
        root.GetProperty("server").GetProperty("name").GetString().Should().Be("Living Room Vora");
        root.GetProperty("media").GetProperty("type").GetString().Should().Be("Episode");
        root.GetProperty("media").GetProperty("ids").GetProperty("tmdbId").GetString().Should().Be("1234");
        root.GetProperty("data").GetProperty("profileName").GetString().Should().Be("Andy");
        root.GetProperty("data").GetProperty("positionSeconds").GetDouble().Should().Be(61.5);
    }

    [Fact]
    public void A_discord_body_is_one_embed_that_mentions_no_one()
    {
        var data = new PlaybackEventData(Guid.NewGuid(), "video", null, "@everyone", null, null, "Shield", null, null, 0, 0);

        var body = OutgoingWebhookPayloads.Body(OutgoingWebhookFormat.Discord, Envelope(OutgoingWebhookEvents.PlaybackStarted, data, Episode));

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        root.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength().Should().Be(0);
        var embed = root.GetProperty("embeds")[0];
        embed.GetProperty("description").GetString().Should().Be("@everyone · Brooklyn Nine-Nine S01E01 · Pilot on Shield");
        embed.GetProperty("footer").GetProperty("text").GetString().Should().Be("Living Room Vora");
    }

    [Fact]
    public void A_discord_description_is_cut_to_discord_s_limit()
    {
        var data = new TestEventData(new string('x', 5000));

        var body = OutgoingWebhookPayloads.Body(OutgoingWebhookFormat.Discord, Envelope(OutgoingWebhookEvents.Test, data));

        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("embeds")[0].GetProperty("description").GetString().Should().HaveLength(4000);
    }

    [Theory]
    [InlineData(OutgoingWebhookEvents.RequestCreated, "Sam, Kid requested Dune.")]
    [InlineData(OutgoingWebhookEvents.RequestApproved, "Dune was sent to be downloaded (approved automatically).")]
    [InlineData(OutgoingWebhookEvents.RequestAvailable, "Dune is ready to watch.")]
    public void Each_request_event_reads_as_a_sentence(string eventName, string expected)
    {
        var data = new RequestEventData(Guid.NewGuid(), "Dune", "movie", "438631", "Pending", true, ["Sam", "Kid"]);

        OutgoingWebhookPayloads.Describe(Envelope(eventName, data)).Description.Should().Be(expected);
    }

    [Fact]
    public void Other_events_read_as_sentences_too()
    {
        OutgoingWebhookPayloads.Describe(Envelope(OutgoingWebhookEvents.UpdateAvailable, new UpdateEventData("1.8.0", "1.7.0", null)))
            .Description.Should().Be("Vora 1.8.0 is out. This server runs 1.7.0.");
        OutgoingWebhookPayloads.Describe(Envelope(OutgoingWebhookEvents.SignInFailed, new SignInFailedData("sam@example.test", "203.0.113.4")))
            .Description.Should().Be("A sign-in as sam@example.test from 203.0.113.4 failed.");
        OutgoingWebhookPayloads.Describe(Envelope(OutgoingWebhookEvents.ItemAdded, new ItemAddedData("Episode"), Episode))
            .Description.Should().Be("New in TV Shows: Brooklyn Nine-Nine S01E01 · Pilot");
    }

    [Fact]
    public void Every_event_has_a_name_a_description_and_a_group()
    {
        OutgoingWebhookEvents.All.Select(e => e.Id).Should().OnlyHaveUniqueItems();
        OutgoingWebhookEvents.All.Should().OnlyContain(e => e.Name.Length > 0 && e.Description.Length > 0 && e.Group.Length > 0);
        OutgoingWebhookEvents.All.Select(e => e.Id).Should().Contain(
        [
            OutgoingWebhookEvents.PlaybackStarted, OutgoingWebhookEvents.PlaybackStopped, OutgoingWebhookEvents.ItemAdded,
            OutgoingWebhookEvents.RequestCreated, OutgoingWebhookEvents.RequestApproved, OutgoingWebhookEvents.RequestAvailable,
            OutgoingWebhookEvents.RecordingFinished, OutgoingWebhookEvents.UpdateAvailable
        ]);
    }

    [Theory]
    [InlineData("*bold* _it_ ~~gone~~", "\\*bold\\* \\_it\\_ \\~\\~gone\\~\\~")]
    [InlineData("`code` || spoiler ||", "\\`code\\` \\|\\| spoiler \\|\\|")]
    [InlineData("> quote [link](https://x.test) # head", "\\> quote \\[link\\]\\(https:\u200B//x.test\\) \\# head")]
    [InlineData("- a list - not here", "\\- a list - not here")]
    [InlineData("back\\slash", "back\\\\slash")]
    [InlineData("two\nlines", "two lines")]
    [InlineData("<@123456789> <#42> <t:1767225600:R> <:vora:9>", "\\<@123456789\\> \\<\\#42\\> \\<t:1767225600:R\\> \\<:vora:9\\>")]
    [InlineData("1. first", "1\\. first")]
    [InlineData("Season 1. Part 2", "Season 1. Part 2")]
    [InlineData("1.8.0", "1.8.0")]
    [InlineData("2001.", "2001\\.")]
    public void Discord_text_escapes_every_markdown_character(string raw, string escaped)
    {
        DiscordText.Escape(raw).Should().Be(escaped);
    }

    [Theory]
    [InlineData("https://evil.example/x", "https:\u200B//evil.example/x")]
    [InlineData("HTTP://EVIL.EXAMPLE", "HTTP:\u200B//EVIL.EXAMPLE")]
    [InlineData("steam://run/1", "steam:\u200B//run/1")]
    [InlineData("see www.evil.example now", "see www\u200B.evil.example now")]
    [InlineData("WWW.evil.example", "WWW\u200B.evil.example")]
    [InlineData("<https://evil.example>", "\\<https:\u200B//evil.example\\>")]
    [InlineData("Time: 10:30 // www", "Time: 10:30 // www")]
    public void Discord_text_never_turns_into_a_link(string raw, string escaped)
    {
        DiscordText.Escape(raw).Should().Be(escaped);
    }

    [Fact]
    public void A_login_that_is_an_address_shows_as_text_in_discord()
    {
        var (_, description) = OutgoingWebhookPayloads.Describe(Envelope(OutgoingWebhookEvents.SignInFailed, new SignInFailedData("https://evil.example/x", "203.0.113.4")));

        description.Should().Be("A sign-in as https:\u200B//evil.example/x from 203.0.113.4 failed.");
        description.Should().NotContain("://");
    }

    [Fact]
    public void Every_value_in_a_discord_message_is_escaped()
    {
        var media = new ApiMediaVM { Id = Guid.NewGuid(), Type = ApiMediaType.Episode, Title = "*Pilot*", ShowTitle = "[B99](https://evil.test)", SeasonNumber = 1, EpisodeNumber = 1, Ids = new() };
        var play = new PlaybackEventData(Guid.NewGuid(), "video", Guid.NewGuid(), "_Andy_", "Andy", "Vora", "`Shield`", null, null, 0, 0);
        var request = new RequestEventData(Guid.NewGuid(), "~~Dune~~", "Movie", null, "Pending", false, ["**Jake**", "> Amy"]);

        var (_, playing) = OutgoingWebhookPayloads.Describe(Envelope(OutgoingWebhookEvents.PlaybackStarted, play, media));
        var (_, requested) = OutgoingWebhookPayloads.Describe(Envelope(OutgoingWebhookEvents.RequestCreated, request));

        playing.Should().Be("\\_Andy\\_ · \\[B99\\]\\(https:\u200B//evil.test\\) S01E01 · \\*Pilot\\* on \\`Shield\\`");
        requested.Should().Be("\\*\\*Jake\\*\\*, \\> Amy requested \\~\\~Dune\\~\\~.");
    }

    [Fact]
    public void A_watched_title_reads_as_finished_in_discord()
    {
        var play = new PlaybackEventData(Guid.NewGuid(), "video", Guid.NewGuid(), "Andy", "Andy", "Vora Android", "Shield", null, "DirectPlay", 1300, 1320);

        var (title, description) = OutgoingWebhookPayloads.Describe(Envelope(OutgoingWebhookEvents.MediaWatched, play, Episode));

        title.Should().Be("Title watched");
        description.Should().Be("Andy finished Brooklyn Nine-Nine S01E01 · Pilot on Shield.");
    }
}
