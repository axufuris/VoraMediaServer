# Online skip markers (TheIntroDB)

Intro, recap, credits and preview markers can come from a **marker provider** instead of, or before, this server's own detection (`docs/analysis-and-markers.md`). The built-in provider is TheIntroDB (`Vora.Plugins/Providers/TheIntroDb/`, plugin id `theintrodb_markers`), a community database looked up by TMDB, TVDB or IMDb id.

## The contract

`IMarkerProvider` (`Vora.Plugins/Interfaces/`) is the one thing a provider implements: `FindMarkersAsync(MarkerLookupQuery)` and an optional `IsPaused`. The query carries what any provider might match on: `IsEpisode`, the title's `ExternalIds` (the show's for an episode), the episode's own `EpisodeIds`, `Season` / `Episode` with the library's `Numbering` (TVDB or TMDB order), the file's `Duration` and the first part's `FilePath`. The answer is a status (`Found`, `NotFound`, `Unavailable`) and `OnlineSegment`s, each an intro, recap, credits or preview with an optional start and end.

Sharing is a second, optional interface, `IMarkerSharing`: `IsSharingAsync` (the provider's own settings say yes) and `ShareMarkerAsync(MarkerShareRequest)` → `Shared`, `Refused` or `Unavailable`. A provider that only reads leaves it off.

Feature settings belong to the server, never to a provider: whether a provider is used is its plugin switch (`PluginSwitch.IsPluginOnAsync`), and when the sync runs and how often a title is asked again are `ServerSetting` columns. Providers are asked in plugin id order; the first to answer a kind wins it.

## Where the settings live

- **Per library** (Manage and Create Library, below the intro and credits switches, `SkipMarkerFields`):
  - **Marker source** (`MediaLibrary.MarkerSource`):
    - `ServerDetection` (Detect on this server). Nothing is sent anywhere.
    - `OnlinePreferred` (Online first, then this server) asks providers first. Anything not found, or not asked yet (a rate limit, a provider down), is detected on this server.
    - `OnlineOnly` (Online providers only) asks providers only and never decodes.
  - **Defaults.** A new movie or TV library starts on `OnlinePreferred`: Create Library preselects it, and `CreateLibraryRequest.MarkerSource` defaults to it, so a library created through the API without the field gets it too. A new library with an online source also has intro and credits ticked, whatever the server-wide detection setting says: Create Library ticks them, and an API create that leaves `enableIntroDetection` / `enableCreditsDetection` out gets them on (with Detect on this server they stay off unless sent). An admin can still untick them. Home video and music libraries are always `ServerDetection` (`DetectsMarkers`). Existing libraries keep what they have; nothing rewrites them. `MediaLibrary.MarkerSource` and the column default stay `ServerDetection`, so a row written before the column existed, and a library restored from a backup made before it, keep detecting on this server. A restored library otherwise keeps the source it was backed up with.
  - The intro and credits switches pick the kinds kept from providers too. A library with both off is never looked up.
  - **Find markers on playback** (`MediaLibrary.FindMarkersOnPlayback`) is shown and saved only with an online source.
  - Turning a library to an online source, or switching on intro or credits in an online library, forgets which of its titles were asked (`ForgetOnlineMarkerChecksAsync`) and queues **Sync Online Markers** for it, since earlier lookups kept only the kinds that were on.
  - Moving a library off `OnlineOnly` clears its titles' `MarkersAnalyzedAt` (`ForgetMarkerAnalysisAsync`), since that source stamps them without decoding, so the next detection run decodes them.
  - With an online source and no marker provider plugin on, the fields say so.
  - **Episode Ordering** (`MediaLibrary.EpisodeOrder`) is read as whose numbers the file names follow, so it picks the ids sent with season and episode.
- **Server** (Scanning & Analysis → Intros & Credits):
  - `OnlineMarkersSyncTime` (03:00, [in the time zone of whoever set it](schedules.md)).
  - `OnlineMarkersRefreshDays` (30, 0–365). 0 asks a title only once.
- **Per provider** (Plugins page, the generic plugin form). TheIntroDB has:
  - `is_enabled` (the plugin switch). On unless an admin switched it off: a plugin with no saved `is_enabled` is on (`PluginSwitch`), so a new server has TheIntroDB on with no key and sharing off, and a server where an admin turned it off (`"false"` saved) keeps it off. Nothing is seeded.
  - `api_key`. Optional for lookups; without one TheIntroDB answers 30 requests per 10 s and 2,000 title lookups a day, and a key raises both. It is required for sharing.
  - `allow_sharing` (off by default).
  - `min_confidence` (percent; TheIntroDB's `confidence` from `details=true`).
  - Each can be seeded from `Vora__PluginSettings__theintrodb_markers__<key>`.

## What is sent

A library with an online source sends TheIntroDB, for each title it looks up, the title's TMDB, TVDB or IMDb id, the season and episode numbers (and TVDB's episode id) and the file's length. File names and paths are never sent, although `MarkerLookupQuery.FilePath` is there for other providers. Without an API key TheIntroDB allows 30 requests per 10 s and 2,000 title lookups a day, so a large library takes days to be asked about in full. In an `OnlinePreferred` library anything not found, or not asked yet, is detected on this server, and the daily sync asks about the rest later. Nothing else goes out unless sharing is on (below). The library form says this under Marker source when an online source is picked.

## Where a marker came from

`MediaItemMarker.Origin` is `Detected`, `Online` or `Manual`:

- Edit markers saves a marker as `Manual` unless it matches what was there to half a second, and then it keeps its origin.
- The migration made the markers of every title holding the `"Markers"` lock `Manual` and stamped them `SharedAt`, since the lock was also used to keep detected markers: they are kept like hand edits but never sent. Everything else was `Detected`.
- Edit markers shows each marker's origin (`MediaMarkerVM.Origin`).
- A file replaced by one that plays differently (`PartTimeline`) turns its title's markers back to `Detected` (`TreatMarkersAsDetectedAsync`) and clears `OnlineMarkersCheckedAt`, so detection and providers start again from the new file. A locked title is left alone.
- `MediaItemMarker.SharedAt` is when a marker was sent to a provider.
- `MediaItem.OnlineMarkersCheckedAt` is when providers were last asked. A provider that could not answer (rate limit, outage) leaves it unset, so the title is asked again.

Merging (`OnlineMarkerMerge`):

- A lookup that finds markers replaces the earlier `Online` markers and the `Detected` ones of the kinds it answered, and keeps earlier `Online` markers of kinds it left out. One that finds nothing changes no marker, so a provider's 404 never wipes a title. `Manual` markers are never replaced, and locked titles are never asked. A marker deleted by hand can come back on a refresh; the lock keeps it gone.
- Detection in **every** library keeps `Manual` markers and decodes only for the kinds they leave open (`KeptFromDetection`, `WithDetected`). In an online library it keeps `Online` markers too. A movie with a TMDB stinger flag still decodes its credits to find the scene. With the intro kept, the head of the file is not decoded (`SkipHeadWindow`). With the credits kept, the tail is not decoded either (`SkipTailWindow`); it starts 60% into the file, so this is most of the decode, and everything read from it (credits, previews, credits scenes) hangs off the credits. Each lookup logs one line, `Online markers for <file>: <kinds>` or `No online markers for <file>`. The stored markers are read again just before saving, so a marker saved during the decode stays.
- The season cluster pass snaps only `Detected` markers, and skips the fingerprint when every episode keeps an intro.
- An open segment (`start_ms` null for intro and recap, `end_ms` null for credits and preview) runs from the start or to the file's `Duration`. Credits with no end and no known length are dropped.

## When providers are asked

- **Analyze** (`MediaAnalyzerManager`):
  - A movie asks before chapters are read.
  - A season asks for each episode not yet checked before the audio fingerprint pass.
  - Re-analyze all asks again about every title last asked before it was requested, and a run resumed after a restart skips the titles it already did (`AskedBefore`).
  - `OnlineOnly` stamps `MarkersAnalyzedAt` after the lookup, so nightly runs don't revisit it.
- **Sync Online Markers** (`QueueSyncOnlineMarkers`, daily at `OnlineMarkersSyncTime` from `ScheduledJobWorker`):
  - It is queued only when `HasDailyWorkAsync` finds a provider on, plus either a library that looks up online or a provider that shares.
  - It looks up every movie and episode in such a library that has never been asked (newest first), then those asked more than `OnlineMarkersRefreshDays` ago (oldest check first).
  - A title asked since the list was made is skipped, so overlapping runs and playback lookups never ask twice.
  - It stops when every provider is paused or 20 titles in a row got no answer, then shares (`SyncAsync` then `ShareAsync`).
- **On playback**:
  - `StreamingEndpoints` calls `IOnlineMarkerManager.FindOnPlaybackIfNeededAsync` with the session's title, never the requested id, which can be a show or season.
  - Whether any library has the switch on is cached for ten minutes (`PlaybackLibrariesCacheKey`, cleared when a library is saved), so `/start` reads nothing more on a server without it.
  - **Find Markers** is queued only for a title never asked. It is a lookup only and never decodes.
- **A scan** asks for its new titles whatever `RunDetections` says. With detection on addition the detection pass asks. Otherwise a new file is looked up on its own, and a library scan queues Sync Online Markers for the library (`QueueSyncIfOnlineAsync`).
- No lookup happens before the file's length is known (`Analysis.Duration`). A title not probed yet is neither asked nor stamped, and the sync leaves it out.

## Files holding more than one episode

A file holding a range of episodes (`EndEpisodeNumber`, `S03E32-E33`; `docs/library-migration.md`) is one title, but providers time markers per episode. The lookup asks for the first episode in the range without the file's length (`MarkerTitleDto.HoldsSeveralEpisodes`), because that length is several episodes long and would pick the wrong cut. Only the intro and recap it answers are kept (`OnlineMarkerTargetDto.TakesOnline`): they start the file just as they start its first episode. Its credits and preview are timed from the start of that episode alone, so they would land in the middle of the file, where Skip credits or autoplay of the next episode would pass over the episodes after it. Detection on this server finds the file's own credits where the library allows it.

None of the file's hand-edited markers are shared, for the same reason. At startup, `RemoveOnlineEndMarkersFromEpisodeRangesAsync` deletes online markers other than intro and recap that an older server stored on such files, except on titles with locked markers, and clears their `MarkersAnalyzedAt` so the next analysis detects them.

## Sharing

`IOnlineMarkerManager.ShareAsync` sends `Manual` markers whose `SharedAt` is empty, in libraries with an online source, to every provider whose `IsSharingAsync` says yes. For TheIntroDB that means `allow_sharing` on and an API key set.

- Markers this server detects are never sent. Credits scenes are not sent either; TheIntroDB has no such kind.
- Saving a hand edit queues **Share Markers** right away when a provider shares. The daily sync sends anything left.
- A refused marker (400, 404, 409 or 422) is marked sent, so it is not retried.
- A marker is marked sent by its title, kind, start and end, not its row id, since every save of a title's markers writes new rows.
- An episode is sent only with the show id of the library's episode order: TVDB numbers with `tvdb_id`, TMDB numbers with `tmdb_id`.
- A rate limit or outage stops the run and leaves the rest for next time.
- Credits or a preview that end within a second of the file's end are sent with no end.

## TheIntroDB specifics

- **Looking up**: `GET https://api.theintrodb.org/v4/media` with one id (`TheIntroDbRequests`).
  - A movie goes by `tmdb_id`, else `tvdb_id`, else `imdb_id`.
  - An episode goes by the show's `tvdb_id` with `season`, `episode` and the episode's own `tvdb_episode_id`, or by the show's `tmdb_id` when the library uses TMDB episode order.
  - `duration_ms` picks the release version.
- **Sharing**: `POST /v4/submit` with a bearer key.
- **HTTP client**: a 15 s timeout and no retries (`AddResilienceHandler("theintrodb")`), so the gate sees every 429 and a submission is never sent twice.
- **Rate gate** (`TheIntroDbRateGate`):
  - Requests are spaced 400 ms apart anonymously and 100 ms with a key.
  - A 429 parks every request. `Retry-After` comes first. A spent daily limit (`X-UsageLimit-SpecificMedia`, `X-UsageLimit`) parks until its reset, or an hour when the reset reads 0. A spent burst limit (`X-RateLimit`) parks until its reset, usually 10 s. A 429 with no reason parks for a minute.
  - A 401 or 403 on a lookup stops lookups until the API key is changed (`RefuseKey`).
  - Five failures in a row (5xx, timeout, connection error) park lookups for 15 minutes. Any answer starts the count again.
  - A passing Test Connection lifts a refused key and a failure park (`Recovered`). It counts a 404 as an answer.
