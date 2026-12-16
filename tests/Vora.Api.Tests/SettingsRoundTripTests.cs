using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vora.Api.Tests.Infra;
using Vora.Application.Settings;
using Vora.Application.Settings.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Api.Tests;

public class SettingsRoundTripTests : IClassFixture<VoraApiTestFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly VoraApiTestFactory _factory;

    public SettingsRoundTripTests(VoraApiTestFactory factory)
    {
        _factory = factory;
    }

    private HttpClient AdminClient()
    {
        var token = JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task GET_server_settings_returns_default_shape()
    {
        var client = AdminClient();

        var response = await client.GetAsync("/api/settings/server", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var settings = await response.Content.ReadFromJsonAsync<ServerSettingsVM>(Json, TestContext.Current.CancellationToken);
        settings.Should().NotBeNull();
        settings!.ServerName.Should().NotBeNullOrEmpty();
        settings.NightlyScanTime.Should().MatchRegex(@"^\d{2}:\d{2}$");
    }

    [Fact]
    public async Task PUT_then_GET_server_settings_preserves_changed_fields()
    {
        var client = AdminClient();

        var current = await client.GetFromJsonAsync<ServerSettingsVM>("/api/settings/server", Json, TestContext.Current.CancellationToken);
        current.Should().NotBeNull();

        current!.ServerName = "Round-Trip Server";
        current.NightlyScanTime = "03:30";
        current.DvrPreRollSeconds = 90;
        current.DailyMixCount = 8;
        current.TimeshiftMaxSessionHours = 4;
        current.HardwareAccelerationType = HardwareAccelerationType.QuickSync;

        var put = await client.PutAsJsonAsync("/api/settings/server", current, Json, TestContext.Current.CancellationToken);
        put.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var refreshed = await client.GetFromJsonAsync<ServerSettingsVM>("/api/settings/server", Json, TestContext.Current.CancellationToken);
        refreshed!.ServerName.Should().Be("Round-Trip Server");
        refreshed.NightlyScanTime.Should().Be("03:30");
        refreshed.DvrPreRollSeconds.Should().Be(90);
        refreshed.DailyMixCount.Should().Be(8);
        refreshed.TimeshiftMaxSessionHours.Should().Be(4);
        refreshed.HardwareAccelerationType.Should().Be(HardwareAccelerationType.QuickSync);
    }

    [Fact]
    public async Task PUT_server_settings_clamps_video_thumbnail_width_to_max_1280()
    {
        var client = AdminClient();

        var current = await client.GetFromJsonAsync<ServerSettingsVM>("/api/settings/server", Json, TestContext.Current.CancellationToken);
        current!.VideoThumbnailWidth = 9999;

        await client.PutAsJsonAsync("/api/settings/server", current, Json, TestContext.Current.CancellationToken);
        var refreshed = await client.GetFromJsonAsync<ServerSettingsVM>("/api/settings/server", Json, TestContext.Current.CancellationToken);

        refreshed!.VideoThumbnailWidth.Should().Be(1280);
    }

    [Fact]
    public async Task PUT_server_settings_clamps_silence_threshold_offset_to_min_minus_40()
    {
        var client = AdminClient();

        var current = await client.GetFromJsonAsync<ServerSettingsVM>("/api/settings/server", Json, TestContext.Current.CancellationToken);
        current!.SilenceThresholdOffsetDb = -999;

        await client.PutAsJsonAsync("/api/settings/server", current, Json, TestContext.Current.CancellationToken);
        var refreshed = await client.GetFromJsonAsync<ServerSettingsVM>("/api/settings/server", Json, TestContext.Current.CancellationToken);

        refreshed!.SilenceThresholdOffsetDb.Should().Be(-40);
    }

    [Fact]
    public async Task PUT_server_settings_clamps_daily_mix_drift_percent()
    {
        var client = AdminClient();

        var current = await client.GetFromJsonAsync<ServerSettingsVM>("/api/settings/server", Json, TestContext.Current.CancellationToken);
        current!.DailyMixDriftPercent = 250;

        await client.PutAsJsonAsync("/api/settings/server", current, Json, TestContext.Current.CancellationToken);
        var refreshed = await client.GetFromJsonAsync<ServerSettingsVM>("/api/settings/server", Json, TestContext.Current.CancellationToken);

        refreshed!.DailyMixDriftPercent.Should().Be(100);
    }

    [Fact]
    public async Task PUT_server_settings_blank_transcoder_temp_directory_defaults_to_transcode()
    {
        var client = AdminClient();

        var current = await client.GetFromJsonAsync<ServerSettingsVM>("/api/settings/server", Json, TestContext.Current.CancellationToken);
        current!.TranscoderTempDirectory = "   ";

        await client.PutAsJsonAsync("/api/settings/server", current, Json, TestContext.Current.CancellationToken);
        var refreshed = await client.GetFromJsonAsync<ServerSettingsVM>("/api/settings/server", Json, TestContext.Current.CancellationToken);

        refreshed!.TranscoderTempDirectory.Should().Be(TranscodeFolder.Default);
    }

    [Fact]
    public async Task Feature_flags_PUT_then_GET_round_trips_each_flag()
    {
        var client = AdminClient();

        var put = await client.PutAsJsonAsync("/api/settings/features", new UpdateFeatureFlagsRequest
        {
            Discover = false,
            ForYou = false,
            ReleaseCalendar = true,
            LiveTv = false,
            Dvr = false,
            InternetRadio = true,
            Podcasts = false
        },
        TestContext.Current.CancellationToken);
        put.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var flags = await client.GetFromJsonAsync<FeatureFlagsVM>("/api/server/features", TestContext.Current.CancellationToken);
        flags.Should().NotBeNull();
        flags!.Discover.Should().BeFalse();
        flags.ForYou.Should().BeFalse();
        flags.ReleaseCalendar.Should().BeTrue();
        flags.Dvr.Should().BeFalse();
        flags.Podcasts.Should().BeFalse();

        // Live TV and Internet Radio are reported as "switched on AND usable".
        // What round-trips is the stored toggle; this server has no IPTV source,
        // so the derived pair reads false however they were saved.
        flags.LiveTvEnabled.Should().BeFalse();
        flags.InternetRadioEnabled.Should().BeTrue();
        flags.LiveTv.Should().BeFalse();
        flags.InternetRadio.Should().BeFalse();
    }

    [Fact]
    public async Task Non_admin_user_cannot_read_server_settings()
    {
        var profileToken = JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: false);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", profileToken);

        var response = await client.GetAsync("/api/settings/server", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
