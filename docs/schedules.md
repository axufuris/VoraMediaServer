# Schedules and time zones

Every repeating time in Vora is saved as **the clock time somebody typed and the time zone they typed it in**, and is shown to everyone else in their own. It is not saved as a UTC time of day: 08:00 in Chicago is 14:00 UTC in winter and 13:00 UTC in summer, so a fixed UTC time would be an hour off for half of the year. The UTC moment of each run is worked out from the two (`ScheduleClock.ToUtc`).

## Who is asking

Every app sends **`X-Vora-Time-Zone`** with each request: the IANA name of the device's time zone, such as `America/Chicago`. `HttpViewerTimeZone` reads it. Without one, or with a name the server doesn't know, times are shown and saved in the **server time zone**. Apps do no time zone arithmetic.

- **Reading:** times come back in the time zone of the request. A weekday or a day of the month moves along when the time crosses midnight.
- **Saving:** a time sent back exactly as it was shown stays as it was saved, zone included. Any other is saved as sent, with the zone of the request. So an admin in New York who changes one setting leaves every other time as the admin in Chicago set it.
- **Whose zone it was:** every answer names the zone a time was set in, so an app can say so when it isn't the viewer's own (`ScheduleZoneNote` on the web).

`ScheduleView` holds the rule; `IScheduleViewer` makes one for the current request.

## The server time zone

*Settings → General → Server time zone* (`ServerSetting.ScheduleTimeZone`), else the clock the server runs on, which is UTC in a container without `TZ`. It decides:

- what "today" is for the server: seasonal collections, the yearly window of smart lists, the calendar, the days in Watch History;
- every time that was saved without a zone, which is every time set before zones were saved. Those keep running when they did.

Changing it moves only the times without a zone of their own. A page that shows times reads the settings again after saving it: sending the old ones back would count as setting them.

## What is saved where

| Schedule | Where its zone is |
| --- | --- |
| Allowed hours of a profile | `ProfileAccessSchedule.TimeZone`, per block; shown by `ScheduleBlocks` ([users-and-access.md](users-and-access.md)) |
| Nightly scan (and the trash purge, music popularity, chronology and content syncs that run with it), finding intros and credits, online markers, preview pictures, the channel check, music mixes, automatic updates | `ServerSetting.TimeZonesBySchedule`, a JSON map by the names in `ServerSchedules` |
| A plugin's setting of type `time` (the AI run, poster overlays) | a second plugin setting, the key with `_time_zone` after it |
| Backups | `BackupSettings.TimeZone` ([backups.md](backups.md)) |

Music mixes are picked from a list ("Every night at 3 AM"), so their hour is not translated: the page names the zone it is in, and sending the viewer's own zone for `musicMixes` in `timeZonesBySchedule` moves it there.

The guide update (`IptvSyncTime`) has no setting and follows the server time zone. Template schedules, recordings and reminders are single moments and are saved in UTC.

`DailyScheduleGate` starts afresh when a schedule's time or zone changes, so moving a time to another zone doesn't run it twice.

Tests: `ScheduleZoneTests`, `WeeklyHoursTests`, `ProfileHoursTests`, `AccessHoursEndpointTests`, `scheduleTimeZones.test.ts`.
