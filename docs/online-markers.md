# Online skip markers (TheIntroDB)

Intro, recap, credits and preview markers can come from a **marker provider** instead of, or before, this server's own detection (`docs/analysis-and-markers.md`). The built-in provider is TheIntroDB (`Vora.Plugins/Providers/TheIntroDb/`, plugin id `theintrodb_markers`), a community database looked up by TMDB, TVDB or IMDb id.

## The contract

`IMarkerProvider` (`Vora.Plugins/Interfaces/`) is the one thing a provider implements: `FindMarkersAsync(MarkerLookupQuery)` and an optional `IsPaused`. The query carries what any provider might match on: `IsEpisode`, the title's `ExternalIds` (the show's for an episode), the episode's own `EpisodeIds`, `Season` / `Episode` with the library's `Numbering` (TVDB or TMDB order), the file's `Duration` and the first part's `FilePath`. The answer is a status (`Found`, `NotFound`, `Unavailable`) and `OnlineSegment`s, each an intro, recap, credits or preview with an optional start and end.

Sharing is a second, optional interface, `IMarkerSharing`: `IsSharingAsync` (the provider's own settings say yes) and `ShareMarkerAsync(MarkerShareRequest)` → `Shared`, `Refused` or `Unavailable`. A provider that only reads leaves it off.

Feature settings belong to the server, never to a provider: whether a provider is used is its plugin switch (`PluginSwitch.IsPluginOnAsync`), and when the sync runs and how often a title is asked again are `ServerSetting` columns. Providers are asked in plugin id order; the first to answer a kind wins it.

## Where the settings live

- **Per library** (Manage and Create Library, below the intro and credits switches, `SkipMarkerFields`):
  - **Marker source** (`MediaLibrary.MarkerSource`):
    - `ServerDetection` (Detect on this server) is the default for every library, new or old. Nothing is sent anywhere.
    - `OnlinePreferred` (Online first, then this server) asks providers first. The server decodes only for an intro or credits no provider had.
    - `OnlineOnly` (Online providers only) asks providers only and never decodes.
  - The intro and credits switches pick the kinds kept from providers too. A library with both off is never looked up.
  - **Find markers on playback** (`MediaLibrary.FindMarkersOnPlayback`) is shown and saved only with an online source.
  - Turning a library to an online source, or switching on intro or credits in an online library, forgets which of its titles were asked (`ForgetOnlineMarkerChecksAsync`) and queues **Sync Online Markers** for it, since earlier lookups kept only the kinds that were on.
- **Server** (System Settings → Core → Online Markers):
  - `OnlineMarkersSyncTime` (03:00, in the schedule time zone).
  - `OnlineMarkersRefreshDays` (30, 0–365). 0 asks a title only once.
- **Per provider** (Plugins page, the generic plugin form). TheIntroDB has:
  - `is_enabled` (the plugin switch).
  - `api_key`. Optional for lookups; without one TheIntroDB answers 30 requests per 10 s and 2,000 title lookups a day, and a key raises both. It is required for sharing.
  - `allow_sharing` (off by default).
  - `min_confidence` (percent; TheIntroDB's `confidence` from `details=true`).
  - Each can be seeded from `Vora__PluginSettings__theintrodb_markers__<key>`.

## Where a marker came from

`MediaItemMarker.Origin` is `Detected`, `Online` or `Manual`:

- Edit markers saves a marker as `Manual` unless it matches what was there to half a second, and then it keeps its origin.
- The migration made the markers of every title holding the `"Markers"` lock `Manual`. Everything else was `Detected`.
- `MediaItemMarker.SharedAt` is when a marker was sent to a provider.
- `MediaItem.OnlineMarkersCheckedAt` is when providers were last asked. A provider that could not answer (rate limit, outage) leaves it unset, so the title is asked again.

Merging (`OnlineMarkerMerge`):

- A lookup that finds markers puts the providers' current answer in place of the earlier `Online` markers and replaces `Detected` markers of the kinds it answered. One that finds nothing changes no marker, so a provider's 404 never wipes a title. `Manual` markers are never replaced, and locked titles are never asked.
- Detection in **every** library keeps `Manual` markers and decodes only for the kinds they leave open (`KeptFromDetection`, `WithDetected`). In an online library it keeps `Online` markers too. A movie with a TMDB stinger flag still decodes its credits to find the scene.
- The season cluster pass snaps only `Detected` markers, and skips the fingerprint when every episode keeps an intro.
- An open segment (`start_ms` null for intro and recap, `end_ms` null for credits and preview) runs from the start or to the file's `Duration`. Credits with no end and no known length are dropped.

## When providers are asked

- **Analyze** (`MediaAnalyzerManager`):
  - A movie asks before chapters are read.
  - A season asks for each episode not yet checked (every episode on Re-analyze all) before the audio fingerprint pass.
  - `OnlineOnly` stamps `MarkersAnalyzedAt` after the lookup, so nightly runs don't revisit it.
- **Sync Online Markers** (`QueueSyncOnlineMarkers`, daily at `OnlineMarkersSyncTime` from `ScheduledJobWorker`):
  - It is queued only when `HasDailyWorkAsync` finds a provider on, plus either a library that looks up online or a provider that shares.
  - It looks up every movie and episode in such a library that has never been asked, or was asked more than `OnlineMarkersRefreshDays` ago, oldest first.
  - It stops when every provider is paused, then shares (`SyncAsync` then `ShareAsync`).
- **On playback**:
  - `StreamingEndpoints` calls `IOnlineMarkerManager.FindOnPlaybackIfNeededAsync` with the session's title, never the requested id, which can be a show or season.
  - Whether any library has the switch on is cached for ten minutes (`PlaybackLibrariesCacheKey`, cleared when a library is saved), so `/start` reads nothing more on a server without it.
  - **Find Markers** is queued only for a title never asked. It is a lookup only and never decodes.
- A scan asks only through the detection it queues (`RunDetections` On addition). With the default Never, a new title in an online library is asked by the next sync, an Analyze or its first play.

## Sharing

`IOnlineMarkerManager.ShareAsync` sends `Manual` markers whose `SharedAt` is empty to every provider whose `IsSharingAsync` says yes. For TheIntroDB that means `allow_sharing` on and an API key set.

- Markers this server detects are never sent. Credits scenes are not sent either; TheIntroDB has no such kind.
- Saving a hand edit queues **Share Markers** right away when a provider shares. The daily sync sends anything left.
- A refused marker (400, 404, 409 or 422) is marked sent, so it is not retried.
- A rate limit or outage stops the run and leaves the rest for next time.
- Credits or a preview that end within a second of the file's end are sent with no end.

## TheIntroDB specifics

- **Looking up**: `GET https://api.theintrodb.org/v4/media` with one id (`TheIntroDbRequests`).
  - A movie goes by `tmdb_id`, else `tvdb_id`, else `imdb_id`.
  - An episode goes by the show's `tvdb_id` with `season`, `episode` and the episode's own `tvdb_episode_id`, or by the show's `tmdb_id` when the library uses TMDB episode order.
  - `duration_ms` picks the release version.
- **Sharing**: `POST /v4/submit` with a bearer key.
- **Rate gate** (`TheIntroDbRateGate`):
  - Requests are spaced 400 ms apart anonymously and 100 ms with a key.
  - A 429 parks every request. `Retry-After` comes first. A spent daily limit (`X-UsageLimit-SpecificMedia`, `X-UsageLimit`) parks until its reset, or an hour when the reset reads 0. A spent burst limit (`X-RateLimit`) parks until its reset, usually 10 s. A 429 with no reason parks for a minute.
