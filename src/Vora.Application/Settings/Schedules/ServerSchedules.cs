using Vora.Application.Settings.ViewModels;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Settings.Schedules;

// The daily times on the settings pages, each with the time zone it was set in.
public static class ServerSchedules
{
    public const string NightlyScan = "nightlyScan";
    public const string Detection = "detection";
    public const string OnlineMarkers = "onlineMarkers";
    public const string VideoThumbnails = "videoThumbnails";
    public const string IptvHealthCheck = "iptvHealthCheck";
    public const string MusicMixes = "musicMixes";
    public const string AutomaticUpdates = "automaticUpdates";

    private const string PluginZoneSuffix = "_time_zone";

    private static readonly string[] All = [NightlyScan, Detection, OnlineMarkers, VideoThumbnails, IptvHealthCheck, MusicMixes, AutomaticUpdates];

    public static string PluginZoneKey(string settingKey) => settingKey + PluginZoneSuffix;

    public static TimeZoneInfo ZoneOf(this ServerSetting settings, string schedule) =>
        ScheduleView.Of(settings.ScheduleTimeZone, null, default).ZoneOf(settings.TimeZonesBySchedule.GetValueOrDefault(schedule));

    public static DateTime NowFor(this ServerSetting settings, string schedule, DateTime utcNow) =>
        TimeZoneInfo.ConvertTimeFromUtc(utcNow, settings.ZoneOf(schedule));

    public static void ShowTo(this ServerSettingsVM vm, ScheduleView view)
    {
        var saved = vm.TimeZonesBySchedule;
        vm.NightlyScanTime = Shown(vm.NightlyScanTime, NightlyScan);
        vm.DetectionScheduleTime = Shown(vm.DetectionScheduleTime, Detection);
        vm.OnlineMarkersSyncTime = Shown(vm.OnlineMarkersSyncTime, OnlineMarkers);
        vm.VideoThumbnailScheduleTime = Shown(vm.VideoThumbnailScheduleTime, VideoThumbnails);
        vm.IptvHealthCheckTime = Shown(vm.IptvHealthCheckTime, IptvHealthCheck);
        vm.TimeZonesBySchedule = All.ToDictionary(name => name, name => view.ZoneOf(saved.GetValueOrDefault(name)).Id);

        string Shown(string time, string name) =>
            TimeSpan.TryParse(time, out var read) ? Clock(view.Show(read, saved.GetValueOrDefault(name)).Time) : time;
    }

    // A time sent back as it was shown keeps the zone it was set in; a changed one is the sender's.
    public static TimeSpan Edit(this ServerSetting settings, string schedule, TimeSpan saved, string? sent, ScheduleView view)
    {
        if (!TimeSpan.TryParse(sent, out var time) || Clock(time) == Clock(view.Show(saved, settings.TimeZonesBySchedule.GetValueOrDefault(schedule)).Time)) return saved;
        settings.SetZone(schedule, view);
        return time;
    }

    public static void SetZone(this ServerSetting settings, string schedule, ScheduleView view)
    {
        var zones = new Dictionary<string, string>(settings.TimeZonesBySchedule);
        if (view.SavedAs.Length == 0) zones.Remove(schedule);
        else zones[schedule] = view.SavedAs;
        settings.TimeZonesBySchedule = zones;
    }

    public static string Clock(TimeSpan time) => time.ToString(@"hh\:mm", System.Globalization.CultureInfo.InvariantCulture);
}
