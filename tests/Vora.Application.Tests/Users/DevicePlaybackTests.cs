using System.Text.Json.Nodes;
using Vora.Application.Users;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Users;

public class DevicePlaybackTests
{
    private static readonly DeviceSettings Defaults = new(20, 1080, 15, 5, 10, false, false, true, false, false, ContinueWatchingTiles.Wide, false);

    private static DeviceSettingsVM Valid() => DeviceSettings.Shipped.ToViewModel();

    [Fact]
    public void A_device_that_saved_nothing_gets_every_default()
    {
        var effective = DevicePlaybackBlob.Parse(null).Effective(Defaults);

        effective.Settings.Should().Be(Defaults);
        effective.MaxAudioChannels.Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("10")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void A_blob_that_is_not_an_object_reads_as_nothing_saved(string stored)
    {
        DevicePlaybackBlob.Parse(stored).Effective(Defaults).Settings.Should().Be(Defaults);
    }

    [Fact]
    public void A_key_the_blob_lacks_falls_to_the_default_and_one_it_has_wins_even_at_zero()
    {
        var effective = DevicePlaybackBlob.Parse("""{"bitrate":0,"maxResolution":720,"soundOnClick":true}""").Effective(Defaults);

        effective.Settings.Bitrate.Should().Be(0);
        effective.Settings.MaxResolution.Should().Be(720);
        effective.Settings.SoundOnClick.Should().BeTrue();
        effective.Settings.SkipBackSeconds.Should().Be(15);
        effective.Settings.SkipForwardSeconds.Should().Be(5);
        effective.Settings.VolumeStepPercent.Should().Be(10);
        effective.Settings.SoundOnNavOpen.Should().BeFalse();
        effective.Settings.SoundOnMove.Should().BeTrue();
        effective.Settings.ConfirmExit.Should().BeFalse();
        effective.Settings.AutoPlayTrailers.Should().BeFalse();
    }

    [Fact]
    public void Keys_in_any_case_are_read_as_the_tv_apps_write_them()
    {
        var effective = DevicePlaybackBlob.Parse("""{"SkipBackSeconds":30,"SkipForwardSeconds":10,"VolumeStepPercent":2,"SoundOnClick":true,"MaxAudioChannels":6}""").Effective(Defaults);

        (effective.Settings.SkipBackSeconds, effective.Settings.SkipForwardSeconds, effective.Settings.VolumeStepPercent, effective.Settings.SoundOnClick, effective.MaxAudioChannels)
            .Should().Be((30, 10, 2, true, 6));
    }

    [Fact]
    public void A_value_of_the_wrong_kind_is_the_same_as_none()
    {
        var effective = DevicePlaybackBlob.Parse("""{"bitrate":"fast","skipBackSeconds":10.5,"skipForwardSeconds":"30","soundOnMove":"yes","confirmExit":1,"autoPlayTrailers":"on","volumeStepPercent":null,"continueWatchingTiles":0}""").Effective(Defaults);

        effective.Settings.Should().Be(Defaults);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(15)]
    [InlineData(30)]
    public void A_skip_step_an_older_app_changed_applies_both_ways(int step)
    {
        var effective = DevicePlaybackBlob.Parse($$"""{"seekStepSeconds":{{step}}}""").Effective(DeviceSettings.Shipped);

        (effective.Settings.SkipBackSeconds, effective.Settings.SkipForwardSeconds).Should().Be((step, step));
    }

    [Theory]
    [InlineData("""{"seekStepSeconds":10}""")]
    [InlineData("""{"SeekStepSeconds":10}""")]
    [InlineData("""{"seekStepSeconds":7}""")]
    [InlineData("""{"seekStepSeconds":"15"}""")]
    [InlineData("""{"bitrate":4}""")]
    public void A_skip_step_an_older_app_left_at_10_or_never_saved_takes_the_defaults(string stored)
    {
        var effective = DevicePlaybackBlob.Parse(stored).Effective(Defaults);

        (effective.Settings.SkipBackSeconds, effective.Settings.SkipForwardSeconds).Should().Be((15, 5));
        DevicePlaybackBlob.Parse(stored).Effective(DeviceSettings.Shipped).Settings.Should()
            .Match<DeviceSettings>(settings => settings.SkipBackSeconds == 10 && settings.SkipForwardSeconds == 30);
    }

    [Fact]
    public void Skip_back_and_forward_win_over_the_older_one_step_and_each_falls_back_on_its_own()
    {
        DevicePlaybackBlob.Parse("""{"seekStepSeconds":15,"skipBackSeconds":5,"skipForwardSeconds":30}""").Effective(Defaults).Settings
            .Should().Match<DeviceSettings>(settings => settings.SkipBackSeconds == 5 && settings.SkipForwardSeconds == 30);
        DevicePlaybackBlob.Parse("""{"seekStepSeconds":15,"skipBackSeconds":5}""").Effective(Defaults).Settings
            .Should().Match<DeviceSettings>(settings => settings.SkipBackSeconds == 5 && settings.SkipForwardSeconds == 15);
        DevicePlaybackBlob.Parse("""{"skipForwardSeconds":10}""").Effective(Defaults).Settings
            .Should().Match<DeviceSettings>(settings => settings.SkipBackSeconds == 15 && settings.SkipForwardSeconds == 10);
    }

    [Fact]
    public void An_admin_write_sets_each_setting_it_changes_and_keeps_the_audio_layout_pick_and_any_other_key()
    {
        var written = DevicePlaybackBlob.Parse("""{"bitrate":4,"maxAudioChannels":6,"somethingElse":"kept"}""")
            .With(new DeviceSettings(40, 2160, 5, 15, 2, true, true, false, true, true, ContinueWatchingTiles.Posters, true), Defaults);

        var json = JsonNode.Parse(written.ToJson())!.AsObject();
        json["bitrate"]!.GetValue<int>().Should().Be(40);
        json["maxResolution"]!.GetValue<int>().Should().Be(2160);
        json["skipBackSeconds"]!.GetValue<int>().Should().Be(5);
        json["skipForwardSeconds"]!.GetValue<int>().Should().Be(15);
        json["volumeStepPercent"]!.GetValue<int>().Should().Be(2);
        json["soundOnClick"]!.GetValue<bool>().Should().BeTrue();
        json["soundOnNavOpen"]!.GetValue<bool>().Should().BeTrue();
        json["soundOnMove"]!.GetValue<bool>().Should().BeFalse();
        json["confirmExit"]!.GetValue<bool>().Should().BeTrue();
        json["autoPlayTrailers"]!.GetValue<bool>().Should().BeTrue();
        json["continueWatchingTiles"]!.GetValue<string>().Should().Be("Posters");
        json["titleLogos"]!.GetValue<bool>().Should().BeTrue();
        json["maxAudioChannels"]!.GetValue<int>().Should().Be(6);
        json["somethingElse"]!.GetValue<string>().Should().Be("kept");
    }

    [Fact]
    public void An_admin_write_leaves_every_setting_it_did_not_change_following_the_server_default()
    {
        var blob = DevicePlaybackBlob.Parse("""{"bitrate":4}""");
        var written = blob.With(blob.Effective(Defaults).Settings with { MaxResolution = 720 }, Defaults);

        JsonNode.Parse(written.ToJson())!.AsObject().Select(property => property.Key).Should().BeEquivalentTo("bitrate", "maxResolution");
        written.Effective(Defaults with { ContinueWatchingTiles = ContinueWatchingTiles.Posters, SkipBackSeconds = 30 }).Settings
            .Should().Match<DeviceSettings>(settings =>
                settings.ContinueWatchingTiles == ContinueWatchingTiles.Posters && settings.SkipBackSeconds == 30 && settings.MaxResolution == 720 && settings.Bitrate == 4);
    }

    [Fact]
    public void A_write_drops_the_older_one_step_so_it_can_never_come_back()
    {
        var written = DevicePlaybackBlob.Parse("""{"SeekStepSeconds":15,"bitrate":4}""")
            .With(DeviceSettings.Shipped with { SkipBackSeconds = 30, SkipForwardSeconds = 5 }, Defaults);

        var json = JsonNode.Parse(written.ToJson())!.AsObject();
        json.Select(property => property.Key.ToLowerInvariant()).Should().NotContain("seekstepseconds");
        DevicePlaybackBlob.Parse(written.ToJson()).Effective(Defaults).Settings.Should().Match<DeviceSettings>(settings =>
            settings.SkipBackSeconds == 30 && settings.SkipForwardSeconds == 5);
    }

    [Fact]
    public void An_admin_write_of_one_skip_leaves_the_other_following_the_default()
    {
        var written = DevicePlaybackBlob.Parse(null).With(Defaults with { SkipBackSeconds = 30 }, Defaults);

        var json = JsonNode.Parse(written.ToJson())!.AsObject();
        json.Select(property => property.Key).Should().Equal("skipBackSeconds");
        DevicePlaybackBlob.Parse(written.ToJson()).Effective(Defaults with { SkipForwardSeconds = 10 }).Settings.SkipForwardSeconds.Should().Be(10);
    }

    [Fact]
    public void An_admin_write_of_one_skip_over_the_older_one_step_writes_both_and_drops_it()
    {
        var written = DevicePlaybackBlob.Parse("""{"seekStepSeconds":30}""").With(Defaults with { SkipBackSeconds = 5, SkipForwardSeconds = 30 }, Defaults);

        var json = JsonNode.Parse(written.ToJson())!.AsObject();
        json.Select(property => property.Key).Should().BeEquivalentTo("skipBackSeconds", "skipForwardSeconds");
        DevicePlaybackBlob.Parse(written.ToJson()).Effective(Defaults).Settings.Should().Match<DeviceSettings>(settings =>
            settings.SkipBackSeconds == 5 && settings.SkipForwardSeconds == 30);
    }

    [Fact]
    public void An_admin_write_replaces_a_key_written_in_another_case_instead_of_adding_a_second()
    {
        var written = DevicePlaybackBlob.Parse("""{"SkipBackSeconds":30,"SkipForwardSeconds":30,"SoundOnClick":true}""")
            .With(DeviceSettings.Shipped with { SkipBackSeconds = 5, SoundOnClick = false }, Defaults);

        var json = JsonNode.Parse(written.ToJson())!.AsObject();
        json.Select(property => property.Key.ToLowerInvariant()).Should().OnlyHaveUniqueItems();
        DevicePlaybackBlob.Parse(written.ToJson()).Effective(Defaults).Settings.Should().Match<DeviceSettings>(settings =>
            settings.SkipBackSeconds == 5 && settings.SkipForwardSeconds == 30 && !settings.SoundOnClick);
    }

    [Fact]
    public void A_write_leaves_the_blob_it_started_from_alone()
    {
        var original = DevicePlaybackBlob.Parse("""{"bitrate":4}""");

        original.With(DeviceSettings.Shipped with { Bitrate = 40 }, Defaults);

        original.ToJson().Should().Be("""{"bitrate":4}""");
    }

    [Fact]
    public void Title_logos_follow_the_server_default_until_the_device_saves_its_own()
    {
        DevicePlaybackBlob.Parse("""{"bitrate":4}""").Effective(Defaults).Settings.TitleLogos.Should().BeFalse();
        DevicePlaybackBlob.Parse("""{"bitrate":4}""").Effective(Defaults with { TitleLogos = true }).Settings.TitleLogos.Should().BeTrue();
        DevicePlaybackBlob.Parse("""{"titleLogos":true}""").Effective(Defaults).Settings.TitleLogos.Should().BeTrue();
        DevicePlaybackBlob.Parse("""{"TitleLogos":false}""").Effective(Defaults with { TitleLogos = true }).Settings.TitleLogos.Should().BeFalse();
        new DeviceSettingsVM().TitleLogos.Should().BeTrue();
    }

    [Fact]
    public void A_valid_set_of_settings_round_trips_through_its_view_model()
    {
        var settings = new DeviceSettings(40, 2160, 30, 5, 2, false, true, false, false, true, ContinueWatchingTiles.Wide, false);

        DeviceSettings.From(settings.ToViewModel()).Should().Be(settings);
    }

    [Theory]
    [InlineData(-1, 0, 10, 30, 5)]
    [InlineData(1001, 0, 10, 30, 5)]
    [InlineData(0, 100, 10, 30, 5)]
    [InlineData(0, 4400, 10, 30, 5)]
    [InlineData(0, -720, 10, 30, 5)]
    [InlineData(0, 0, 7, 30, 5)]
    [InlineData(0, 0, 10, 20, 5)]
    [InlineData(0, 0, 0, 30, 5)]
    [InlineData(0, 0, 10, 0, 5)]
    [InlineData(0, 0, 10, 30, 3)]
    public void A_setting_out_of_range_is_refused(int bitrate, int maxResolution, int skipBack, int skipForward, int volumeStep)
    {
        var settings = Valid();
        settings.Bitrate = bitrate;
        settings.MaxResolution = maxResolution;
        settings.SkipBackSeconds = skipBack;
        settings.SkipForwardSeconds = skipForward;
        settings.VolumeStepPercent = volumeStep;

        var act = () => DeviceSettings.From(settings);

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 720)]
    [InlineData(40, 2160)]
    [InlineData(1000, 4320)]
    public void The_choices_the_apps_offer_are_accepted(int bitrate, int maxResolution)
    {
        var settings = Valid();
        settings.Bitrate = bitrate;
        settings.MaxResolution = maxResolution;

        DeviceSettings.From(settings).Bitrate.Should().Be(bitrate);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(30)]
    public void Every_skip_step_the_apps_offer_is_accepted_both_ways(int step)
    {
        var settings = Valid();
        settings.SkipBackSeconds = step;
        settings.SkipForwardSeconds = step;

        DeviceSettings.From(settings).Should().Match<DeviceSettings>(saved => saved.SkipBackSeconds == step && saved.SkipForwardSeconds == step);
    }

    [Fact]
    public void The_shipped_settings_skip_back_10_and_forward_30()
    {
        DeviceSettings.Shipped.Should().Be(new DeviceSettings(0, 0, 10, 30, 5, true, true, true, true, true, ContinueWatchingTiles.Posters, true));
        DevicePlaybackBlob.Parse(null).Effective(DeviceSettings.Shipped).Settings.Should().Be(DeviceSettings.Shipped);
    }

    [Fact]
    public void A_view_model_that_never_set_the_skips_goes_back_10_and_forward_30()
    {
        var settings = new DeviceSettingsVM { VolumeStepPercent = 5 };

        DeviceSettings.From(settings).Should().Match<DeviceSettings>(saved => saved.SkipBackSeconds == 10 && saved.SkipForwardSeconds == 30);
    }

    [Fact]
    public void Confirm_exit_is_on_for_a_blob_from_before_it_and_a_saved_off_survives_a_write_of_another_setting()
    {
        var old = DevicePlaybackBlob.Parse("""{"bitrate":4,"seekStepSeconds":30,"soundOnClick":false,"soundOnNavOpen":true,"soundOnMove":true}""");
        old.Effective(DeviceSettings.Shipped).Settings.ConfirmExit.Should().BeTrue();

        var off = DevicePlaybackBlob.Parse(old.With(old.Effective(DeviceSettings.Shipped).Settings with { ConfirmExit = false }, DeviceSettings.Shipped).ToJson());
        off.Effective(DeviceSettings.Shipped).Settings.ConfirmExit.Should().BeFalse();

        var rewritten = DevicePlaybackBlob.Parse(off.With(off.Effective(DeviceSettings.Shipped).Settings with { Bitrate = 40 }, DeviceSettings.Shipped).ToJson());
        rewritten.Effective(DeviceSettings.Shipped).Settings.Should().Match<DeviceSettings>(settings =>
            settings.Bitrate == 40 && !settings.ConfirmExit && settings.SkipBackSeconds == 30 && settings.SkipForwardSeconds == 30 && !settings.SoundOnClick);
    }

    [Fact]
    public void A_view_model_that_never_set_confirm_exit_asks_before_closing()
    {
        var settings = new DeviceSettingsVM { SkipBackSeconds = 10, SkipForwardSeconds = 30, VolumeStepPercent = 5 };

        DeviceSettings.From(settings).ConfirmExit.Should().BeTrue();
    }

    [Fact]
    public void Trailers_play_for_a_blob_from_before_the_setting_and_a_saved_off_survives_a_write_of_another_setting()
    {
        var old = DevicePlaybackBlob.Parse("""{"bitrate":4,"seekStepSeconds":30,"soundOnClick":false,"confirmExit":false}""");
        old.Effective(DeviceSettings.Shipped).Settings.AutoPlayTrailers.Should().BeTrue();

        var off = DevicePlaybackBlob.Parse(old.With(old.Effective(DeviceSettings.Shipped).Settings with { AutoPlayTrailers = false }, DeviceSettings.Shipped).ToJson());
        off.Effective(DeviceSettings.Shipped).Settings.AutoPlayTrailers.Should().BeFalse();

        var rewritten = DevicePlaybackBlob.Parse(off.With(off.Effective(DeviceSettings.Shipped).Settings with { Bitrate = 40 }, DeviceSettings.Shipped).ToJson());
        rewritten.Effective(DeviceSettings.Shipped).Settings.Should().Match<DeviceSettings>(settings =>
            settings.Bitrate == 40 && !settings.AutoPlayTrailers && !settings.ConfirmExit && settings.SkipBackSeconds == 30);
    }

    [Fact]
    public void A_view_model_that_never_set_trailers_plays_them()
    {
        var settings = new DeviceSettingsVM { SkipBackSeconds = 10, SkipForwardSeconds = 30, VolumeStepPercent = 5 };

        DeviceSettings.From(settings).AutoPlayTrailers.Should().BeTrue();
    }

    [Fact]
    public void A_device_that_never_picked_a_tile_style_follows_the_server_default()
    {
        var blob = DevicePlaybackBlob.Parse("""{"bitrate":4}""");

        blob.Effective(Defaults).Settings.ContinueWatchingTiles.Should().Be(ContinueWatchingTiles.Wide);
        blob.Effective(DeviceSettings.Shipped).Settings.ContinueWatchingTiles.Should().Be(ContinueWatchingTiles.Posters);
    }

    [Theory]
    [InlineData("""{"continueWatchingTiles":"Posters"}""", ContinueWatchingTiles.Posters)]
    [InlineData("""{"continueWatchingTiles":"posters"}""", ContinueWatchingTiles.Posters)]
    [InlineData("""{"ContinueWatchingTiles":"POSTERS"}""", ContinueWatchingTiles.Posters)]
    [InlineData("""{"continueWatchingTiles":"Big"}""", ContinueWatchingTiles.Wide)]
    [InlineData("""{"continueWatchingTiles":null}""", ContinueWatchingTiles.Wide)]
    public void A_tile_style_is_read_in_any_case_and_one_the_server_does_not_know_follows_the_default(string stored, ContinueWatchingTiles expected)
    {
        DevicePlaybackBlob.Parse(stored).Effective(Defaults).Settings.ContinueWatchingTiles.Should().Be(expected);
    }

    [Fact]
    public void A_tile_style_the_server_does_not_have_is_refused()
    {
        var settings = Valid();
        settings.ContinueWatchingTiles = (ContinueWatchingTiles)7;

        var act = () => DeviceSettings.From(settings);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_view_model_that_never_set_the_tile_style_draws_posters()
    {
        var settings = new DeviceSettingsVM { SkipBackSeconds = 10, SkipForwardSeconds = 30, VolumeStepPercent = 5 };

        DeviceSettings.From(settings).ContinueWatchingTiles.Should().Be(ContinueWatchingTiles.Posters);
    }

    [Fact]
    public void A_client_save_keeps_every_key_it_leaves_out()
    {
        var saved = DevicePlaybackBlob.Parse("""{"bitrate":4,"continueWatchingTiles":"Wide","maxAudioChannels":6}""")
            .Underneath("""{"bitrate":8,"soundOnClick":false}""", Defaults);

        var json = JsonNode.Parse(saved)!.AsObject();
        json["bitrate"]!.GetValue<int>().Should().Be(8);
        json["soundOnClick"]!.GetValue<bool>().Should().BeFalse();
        json["continueWatchingTiles"]!.GetValue<string>().Should().Be("Wide");
        json["maxAudioChannels"]!.GetValue<int>().Should().Be(6);
    }

    [Fact]
    public void A_key_a_client_save_sends_as_null_goes_back_to_the_server_default()
    {
        var saved = DevicePlaybackBlob.Parse("""{"bitrate":4,"continueWatchingTiles":"Posters"}""")
            .Underneath("""{"continueWatchingTiles":null}""", Defaults);

        var effective = DevicePlaybackBlob.Parse(saved).Effective(Defaults).Settings;
        effective.ContinueWatchingTiles.Should().Be(ContinueWatchingTiles.Wide);
        effective.Bitrate.Should().Be(4);
    }

    [Fact]
    public void A_client_save_in_another_case_replaces_the_stored_key_instead_of_adding_a_second()
    {
        var saved = DevicePlaybackBlob.Parse("""{"SoundOnClick":true,"SkipBackSeconds":30}""")
            .Underneath("""{"soundOnClick":false}""", Defaults);

        var json = JsonNode.Parse(saved)!.AsObject();
        json.Select(property => property.Key.ToLowerInvariant()).Should().OnlyHaveUniqueItems();
        DevicePlaybackBlob.Parse(saved).Effective(Defaults).Settings.Should().Match<DeviceSettings>(settings =>
            !settings.SoundOnClick && settings.SkipBackSeconds == 30);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void A_client_save_that_is_not_an_object_is_kept_as_it_was_sent(string sent)
    {
        DevicePlaybackBlob.Parse("""{"bitrate":4}""").Underneath(sent, Defaults).Should().Be(sent);
    }

    [Fact]
    public void A_save_from_an_app_that_knows_only_the_one_step_drops_the_two_steps_stored_before_it()
    {
        var saved = DevicePlaybackBlob.Parse("""{"skipBackSeconds":5,"SkipForwardSeconds":15,"bitrate":4}""")
            .Underneath("""{"seekStepSeconds":30,"soundOnClick":false}""", Defaults);

        DevicePlaybackBlob.Parse(saved).Effective(Defaults).Settings.Should().Match<DeviceSettings>(settings =>
            settings.SkipBackSeconds == 30 && settings.SkipForwardSeconds == 30 && settings.Bitrate == 4 && !settings.SoundOnClick);
    }

    [Fact]
    public void A_save_that_sends_one_of_the_two_steps_keeps_the_other_one_stored()
    {
        var saved = DevicePlaybackBlob.Parse("""{"skipBackSeconds":5,"skipForwardSeconds":15}""")
            .Underneath("""{"seekStepSeconds":30,"skipBackSeconds":10}""", Defaults);

        DevicePlaybackBlob.Parse(saved).Effective(Defaults).Settings.Should().Match<DeviceSettings>(settings =>
            settings.SkipBackSeconds == 10 && settings.SkipForwardSeconds == 15);
    }

    [Fact]
    public void An_older_app_sending_back_the_step_it_was_given_keeps_the_two_steps_stored()
    {
        var saved = DevicePlaybackBlob.Parse("""{"skipBackSeconds":10,"skipForwardSeconds":15}""")
            .Underneath("""{"seekStepSeconds":10,"bitrate":8}""", Defaults);

        JsonNode.Parse(saved)!.AsObject().Select(property => property.Key.ToLowerInvariant()).Should().NotContain("seekstepseconds");
        DevicePlaybackBlob.Parse(saved).Effective(Defaults).Settings.Should().Match<DeviceSettings>(settings =>
            settings.SkipBackSeconds == 10 && settings.SkipForwardSeconds == 15 && settings.Bitrate == 8);
    }

    [Fact]
    public void An_older_app_sending_back_the_default_step_leaves_both_skips_following_the_defaults()
    {
        var saved = DevicePlaybackBlob.Parse(null).Underneath("""{"seekStepSeconds":15,"bitrate":8}""", Defaults);

        DevicePlaybackBlob.Parse(saved).Effective(Defaults with { SkipForwardSeconds = 30 }).Settings.Should().Match<DeviceSettings>(settings =>
            settings.SkipBackSeconds == 15 && settings.SkipForwardSeconds == 30);
    }

    [Fact]
    public void A_first_client_save_is_kept_as_it_was_sent()
    {
        DevicePlaybackBlob.Parse(null).Underneath("""{"bitrate":4}""", Defaults).Should().Be("""{"bitrate":4}""");
    }
}
