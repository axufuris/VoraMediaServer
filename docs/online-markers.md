# Online skip markers (TheIntroDB)

Intro, recap, credits and preview markers can come from a **marker provider** instead of, or before, this server's own detection (`docs/analysis-and-markers.md`). The built-in provider is TheIntroDB (`Vora.Plugins/Providers/TheIntroDb/`, plugin id `theintrodb_markers`), a community database looked up by TMDB, TVDB or IMDb id.

## Where the settings live

- **Per library** (Manage and Create Library, beside the intro and credits switches, `SkipMarkerFields`): **Marker source** (`MediaLibrary.MarkerSource`) and **Find markers on playback** (`MediaLibrary.FindMarkersOnPlayback`).
  - `ServerDetection` (Detect on this server, the default for every library, new or old): the pipeline as it was. Nothing is sent anywhere.
  - `Off`: nothing is looked for on a schedule, on addition or on playback. An admin's Analyze still detects (a forced run treats Off like server detection). Saved markers stay.
  - `OnlinePreferred` (Online first, then this server): providers first; the server decodes only for an intro or credits no provider had.
  - `OnlineOnly`: providers only, never a decode.
  - Turning a library to an online source queues **Sync Online Markers** for it.
- **Per provider** (Plugins page, the generic plugin form): `is_enabled` (Get markers from this provider), `api_key` (optional for lookups: raises the limits from 30 to 120 requests per 10 s and 5,000 to 100,000 a day; required for sharing), `allow_sharing`, `share_detected`, `priority` (lower asks first and wins a kind both answer), `min_confidence` (percent; TheIntroDB's `confidence` from `details=true`), `refresh_days` (30; 0 never asks again), `sync_time` (03:00, the server's schedule time zone). Seedable from `Vora__PluginSettings__theintrodb_markers__<key>`.

## Where a marker came from

`MediaItemMarker.Origin` is `Detected`, `Online` or `Manual` (saved from Edit markers when it differs from what was there). `MediaItemMarker.SharedAt` is when it was sent to a provider. `MediaItem.OnlineMarkersCheckedAt` is when providers were last asked; a provider that could not answer (rate limit, outage) leaves it unset so the title is asked again.

Merging (`OnlineMarkerMerge`):

- An online lookup replaces `Detected` markers of the kinds it answered and keeps the rest; `Manual` markers are never replaced. Locked titles are never asked.
- A detection run in an online library fills only the kinds no online marker holds (`WithDetected(keepOnline: true)`); a movie with a TMDB stinger flag still decodes its credits to find the scene. In a server-detection library detection replaces everything, as before.
- The season cluster pass snaps only `Detected` markers.
- An open segment (`start_ms` null for intro/recap, `end_ms` null for credits/preview) runs from the start or to the file's `Duration`; credits with no end and no known length are dropped.

## When providers are asked

- **Analyze** (`MediaAnalyzerManager`): a movie asks before chapters are read; a season asks for each episode not yet checked (every episode on Re-analyze all) before the audio fingerprint pass, and skips that pass when every episode has an online intro. `OnlineOnly` stamps `MarkersAnalyzedAt` after the lookup so nightly runs don't revisit it.
- **Sync Online Markers** (`QueueSyncOnlineMarkers`, daily at the provider's `sync_time` from `ScheduledJobWorker`): every movie and episode in an online library never asked or asked more than `refresh_days` ago, oldest first, stopping when no provider is answering; then shares.
- **On playback** (`StreamingEndpoints` → `IOnlineMarkerManager.FindOnPlaybackIfNeededAsync`): when the library has Find markers on playback on and the title still lacks what its source looks for, **Find Markers** is queued: a lookup, then a non-forced detection of the one title.

## Sharing

`IOnlineMarkerManager.ShareAsync` sends markers whose `SharedAt` is empty: `Manual` ones when `allow_sharing` is on, and `Detected` intros and credits too with `share_detected`. Both need an API key, and both are off by default. Hand edits queue **Share Markers** right away; the daily sync shares the rest. A marker the provider refuses (400/404/409/422) is marked sent so it is not retried; a rate limit or outage stops the run and leaves the rest for next time. Vora's detection has no confidence score, so there is no confidence threshold for sharing.

## TheIntroDB specifics

`GET https://api.theintrodb.org/v4/media` with one id: a movie by `tmdb_id` (else `tvdb_id`, else `imdb_id`); an episode by the show's `tvdb_id` plus `season`, `episode` and the episode's own `tvdb_episode_id`, or by the show's `tmdb_id` when the library uses TMDB episode order. `duration_ms` picks the release version. `POST /v4/submit` with a bearer key shares (`TheIntroDbRequests`). Requests are spaced 400 ms apart anonymously and 100 ms with a key, and a 429 parks every lookup until `X-UsageLimit-Reset` / `X-RateLimit-Reset` / `Retry-After` (at most 24 h) (`TheIntroDbRateGate`).
