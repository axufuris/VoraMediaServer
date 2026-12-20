# Plugin system

Plugins extend Vora at runtime with new providers — metadata sources, artwork sources, IPTV providers, collection sync sources, chronology providers, etc.

## Layout

- **`/src/Vora.Plugins/`** — single project containing:
  - `Interfaces/` — provider contracts (`IVoraPlugin`, `IArtworkProvider`, `ICollectionSyncProvider`, `ILibrarySyncProvider`, …) and adapter interfaces (`IPluginSettingsProvider`, `IRequestServerLookup`).
  - `Dtos/` — DTOs that cross the plugin boundary (`PluginSettingDefinitionDto`, `CollectionSyncItemDto`, `LibrarySyncPinDto`, …).
  - `Providers/<Source>/` — built-in concrete providers (e.g. `Tmdb/`, `Trakt/`, `Plex/`). One folder per upstream source; a folder may contain multiple provider classes (e.g. `Radarr/RadarrRequestProvider.cs` + `Radarr/RadarrCalendarProvider.cs`).
- **`<install>/Plugins/*.dll`** — external (third-party) plugin assemblies dropped in at runtime. The loader scans this folder recursively at startup. External plugins reference `Vora.Plugins` for the contracts and `Vora.Domain` only if entity shapes are required.

## Provider categories

Vora plugins fall into these provider interfaces (defined in `Vora.Plugins/Interfaces/`):

- **Metadata provider** — looks up media metadata by external ID or title (e.g. TMDB, IMDB, TVDB). The built-in TMDB provider (`Providers/Tmdb/TmdbMetadataProvider.cs`) also maps `external_ids.tvdb_id` onto results — free for TV shows. **Movies** don't get a TVDB id from TMDB; the opt-in `ServerSetting.ResolveMovieTvdbIds` (off by default) makes the nightly metadata pass run an extra TVDB search to backfill missing movie **and** show `TvdbId`s (`MetadataManager.ResolveTvdbIdForMovieAsync` / `ResolveTvdbIdForShowAsync`). Admins can also trigger a one-time backfill via `POST /metadata/resolve-tvdb-ids` (Core Settings → "Resolve now"). Items that already have a `TvdbId`, and movies that come back empty, aren't re-searched every night.
  - **Crew is credited by job, never by department** (`Providers/Tmdb/TmdbCrewJobs.cs`). TMDB's Directing department also holds assistant, second-unit and stage directors and script supervisors, Production holds casting and production managers, and Writing holds story editors and writers' assistants; mapping departments once credited three assistant directors ahead of the director of Top Gun: Maverick. Director is the `Director`, `Co-Director` or `Series Director` job; Writer is an authorship or source credit (`Screenplay`, `Writer`, `Story`, `Teleplay`, `Novel`, `Characters`, `Book`, …); Producer is a producer credit of the production (`Producer`, `Executive Producer`, `Co-Producer`, `Line Producer`, …, not casting, post, VFX or music producers); Creator is `created_by`. Every other job is left out. A crew entry's `job`, or each `jobs[].job` of `aggregate_credits`, is read (`TmdbCredits`). Actors come first in billing order, then crew ranked director, creator, writers, producers, which is the `Order` the detail page's Directors follow. Episodes keep only directors and writers. TVDB's people types map the same way: `Executive Producer` and `Showrunner` are Producer, `Crew` is left out. A refresh **replaces** each person's roles on the title and drops anyone no longer credited (`MetadataMappingService.ProcessCastExplicitAsync`), so a forced refresh corrects credits saved by an older mapping.
  - **Episodes come a season at a time** (`IMetadataProvider.FetchSeasonEpisodesAsync(showId, seasonNumber)`, keyed by episode number; the default returns `null`). TMDB answers from one `tv/{id}/season/{n}` request, TVDB from its per-show episode list (`series/{id}/episodes/default/{lang}`, up to 5 pages, once per show). Each result carries the episode's text, its credits (TMDB: guest stars and crew), its score (`Rating`) and its still (`PosterUrl` / `BackgroundUrl`). `MetadataFetchService` keeps each season's answer for the scope, so a show costs one request per season, and asks `FetchEpisodeMetadataAsync` only for an episode the answer lacks (or a provider without the batch). Both providers pace only real requests, never a cached answer.
- **Artwork provider** — fetches posters/backdrops/banners for movies, shows, seasons and collections. **Never asked about an episode**: an episode's picture is the still in its own metadata, else an image beside its file (`LocalArtworkProvider`, when the library reads local artwork), else, for a title kept local, a frame of the video (`IVideoFrameArtworkService`). No artwork provider had episode art: TMDB, TVDB and Fanart.tv answered nothing for `"Episode"`, while MediUX looked the episode's TMDB id up as a movie and MyAnimeList searched anime by the episode's title.
- **Ratings provider** — one score per library rating slot (`IRatingsProvider.FetchRatingAsync`), with `IsCurrentlyAvailable` false while a quota breaker is open (OMDb's or MDbList's daily limit, a refused key, an outage). OMDb sends its limit and a refused key as HTTP 401 with a JSON `Error`, so `OmdbLookups` reads the body whatever the status; a provider that goes unavailable during its own lookup counts as not asked (`FetchSlotAsync`), so the title is not stamped `RatingsCheckedAt` and is asked again later, and a score its own source stops answering stays (`ApplyRatingsAsync` clears only a score from another source). A provider that borrows another plugin's key names it in `SettingsFromPluginId` (`omdb_metacritic` → `omdb_imdb`; `mdblist_rotten_tomatoes` and `mdblist_rotten_tomatoes_audience` → `mdblist_collection_sync`, one MDbList lookup fills both), and the library pickers offer it only once that key is saved. Saving a new `api_key` on a ratings provider's own plugin, or on the one it names in `SettingsFromPluginId`, lifts its breaker (`IRatingsProvider.ResumeLookups`) and queues a ratings pass for each library with a slot that uses it (`SystemSettingsManager.UpdatePluginSettingsAsync`; `TmdbRatingsProvider` reads `tmdb_metadata`'s key without naming it and has no breaker, so a TMDB key queues nothing), so a key activated after a refused lookup works without waiting for the nightly scan; saving the same key again, clearing it, or switching the plugin on or off does neither. OMDb stopped returning Rotten Tomatoes in November 2026: `omdb_rotten_tomatoes` is gone, and at startup `RetiredRatingsProviders` moves a library that still names it to MDbList's Rotten Tomatoes (MDbList key saved), else to OMDb Metacritic for a movie library, else to nothing, and asks its titles again. Changing a library's rating sources forgets its movies' and shows' `RatingsCheckedAt` (episodes keep theirs, so a TV library doesn't re-ask every episode at once) and queues a ratings pass, which also takes titles whose stored score came from another source; the pass first sets its seasons from their own saved scores (`SeasonRatingsRefresher`, see `docs/artwork-image-cache.md`), since it never asks a provider about a season. `ScoreComesWithMetadataFrom` names a metadata provider whose results already carry this score (`TmdbRatingsProvider` → `tmdb_metadata`): for an **episode** in a library using that metadata provider, the slot is filled from the season's answer during the metadata refresh and the ratings refresh keeps it instead of asking. TMDB can't look an episode up by its own id, so `TmdbRatingsProvider` finds one by IMDb or TVDB id (`find`, `tv_episode_results`) and never sends an episode's id to `tv/{id}`, which named a different show. It never looks a season up at all: a season's own TMDB id and TVDB id also name other shows at `tv/{id}` and in `find`'s `tv_results`, so a season's TMDB score comes only with its show's metadata (the season list of `tv/{id}`), in the slot whose source is TMDB, and a season without one draws its show's.
- **More than two ratings per library** (issue #546): Third Party Rating 1 and 2 stay the first two slots, and the first stays the main rating (smart playlists' Audience Rating rule, the Popular and best-rated rows, the library page's Critic Rating sort). Any after them are `MediaLibrary.MoreRatingProviderIds`, an ordered list (`text` holding JSON) that the library pages edit together with the first two as one list (`RatingProvidersField`: Add rating, move up and down, remove; `ratingProviderList.ts` turns the list into the two slots and the rest). `UpdateLibraryRequest.MoreRatingProviderIds` left out keeps the list, so an older client can't clear it; `RatingProviderLists.More` drops blanks, repeats and the first two's providers, and a change to any of them queues a ratings pass. Their scores are `MediaItem.MoreRatings`, `{ Name, Value }` in the library's order. `GetMoreRatingsAsync` asks each provider through the same `FetchSlotAsync` as the first two (an episode keeps a score its metadata carried, from `GetMoreRatingsInMetadata`), a source already in the first two slots is asked once, and `MoreRatings.Merge` applies the same rules: a provider not asked (quota, or switched off) keeps its score, one that answered without a score loses it, a source no longer listed is dropped. A title is stamped `RatingsCheckedAt` only when every switched-on provider was asked, and the missing-ratings passes take a title missing any listed source (read in memory, since the column is JSON). The details page shows them after the first two, the library page offers a sort for each by its name (`rating:<name>`, remembered per library like the others), a season shows its show's for sources it has none of, and the poster overlay draws them below the first three (`docs/artwork-image-cache.md`). Smart playlist rules still read the main rating only.
- **IPTV provider** — supplies channels, EPG, stream URLs at the plugin contract level. Distinct from the user-facing `IptvPlaylist` / `IptvEpgSource` aggregates documented in `docs/iptv-and-dvr.md`; an IPTV provider plugin would typically feed data into those aggregates (e.g. HDHomeRun integration).
- **Discovery provider** — supplies browsable rows, search, and item details for titles that aren't in the library (built-ins: `Providers/Tmdb/TmdbDiscoveryProvider.cs`, `Providers/MyAnimeList/`). `GetItemDetailsAsync` returns a `DiscoveryItemDetailsDto` carrying overview, backdrop, next air date, runtime, rating, genres, studios, cast **and crew**, and trailers. Fill in every field the source actually has — the client hero renders whatever it's given and omits the rest, so a sparse provider silently produces a sparse page. Two things to copy from the TMDB provider: crew is matched on the member's **job** (`"Director"`), not their `department` (`"Directing"` also contains assistant and second-unit directors, which credits seven people on a one-director film), and crew is appended to the same `Cast` list rather than a separate collection, so the shared `CastRow` picks it up with no extra wiring. Provider results are memory-cached for 24h per `{type}/{externalId}/{language}`. `IsConfiguredAsync` gates the whole feature the way it does for subtitle search: `FeatureFlagsVM.Discover` is derived from it, and the clients hide the Discover nav entry when no provider reports ready — a provider with no key contributes no rows, so an unconfigured one must answer **false** rather than leaving an empty page in the navigation.
- **Collection sync provider** — pulls list contents from external sources (Trakt lists, custom feeds)
- **Chronology provider** — supplies a custom watch order for a collection (e.g. timeline-based MCU order)
- **Recommendation provider** — supplies For You rows for a profile (built-ins: `LocalRecommendationProvider`, `OpenAiRecommendationProvider`). For You never calls one while a page waits: it shows the rows the provider last built and rebuilds them in the background (`docs/for-you.md`). `IRecommendationProvider.MakesOutsideCalls` (default `true`) says how: a provider that answers from Vora's own database alone returns `false`, and is then built while the page waits the first time and rebuilt after each new play or rating; any other is built only in the background and kept for 12 hours. Leave it `true` if the provider calls another service.
- **Media webhook provider** — a template for one kind of webhook sender: it turns that source's payload into a list of file changes, and Vora does the rest (`docs/media-webhooks.md`). It has no plugin settings; an admin adds any number of **connections** from a template (rows in `WebhookConnections`, each with its own address, secret and path mappings). Built-ins: `Providers/Radarr/RadarrWebhookProvider.cs`, `Sonarr/SonarrWebhookProvider.cs`, `Lidarr/LidarrWebhookProvider.cs` and `Custom/CustomWebhookProvider.cs` (any system, configured by field paths).
- **Marker provider** — intro, recap, credits and preview markers looked up online (`IMarkerProvider`; built-in: `Providers/TheIntroDb/`). `FindMarkersAsync(MarkerLookupQuery)` gets the title's ids, the episode's own ids, season and episode with the library's numbering, the duration and the file path, and answers Found, NotFound or Unavailable (a rate limit or outage, so the title is asked again); `IsPaused` lets a sync stop while every provider is rate-limited. A provider that takes markers back also implements `IMarkerSharing` (`IsSharingAsync`, `ShareMarkerAsync`). Whether one is used is its plugin switch (on until an admin switches it off, so TheIntroDB is on, keyless and not sharing, on a new server); the sync time and how often a title is asked again are server settings (`OnlineMarkersSyncTime`, `OnlineMarkersRefreshDays`), never a provider's. See `docs/online-markers.md`.
- **Subtitle search provider** — searches an online source for subtitles and downloads them (built-in: `Providers/OpenSubtitles/`). Configurable from Docker like any other plugin — `Vora__PluginSettings__opensubtitles_search__api_key`, `__auth_mode` (`apikey` / `account`), `__username`, `__password`, `__default_languages`; see the matrix in the README. `IsConfiguredAsync` gates the whole feature: `FeatureFlagsVM.SubtitleSearch` is derived from it, and the clients hide Find Subtitles when nothing reports ready — so an unconfigured provider must answer **false** rather than surfacing a button whose every search comes back empty. `SubtitleSearchManager` honours `ServerSetting.SubtitleSearchProviderId` only while that provider is configured, then falls through to any other that is. See `docs/subtitles.md`.

When adding a **new** provider interface:

1. Add the interface to `Vora.Plugins/Interfaces/`.
2. Add it to the `PluginProviderInterfaces` array in `Vora.Api/Extensions/PluginLoaderExtensions.cs` so the loader discovers it.

**Never return a `Vora.Plugins` DTO straight out of an API endpoint.** Map it to a `*VM` in `Vora.Application` first (e.g. `DiscoveryItemDetailsVM.FromDto`). A plugin DTO on the wire ends up in the OpenAPI document and therefore in every generated native client — see `docs/clients/openapi-codegen.md`.

## Loader

`Vora.Api/Extensions/PluginLoaderExtensions.cs` exposes `services.AddVoraPlugins(path)`. It:

- Scans built-in and external assemblies under the given path.
- Finds every concrete `IVoraPlugin` and every concrete implementation of one of the `PluginProviderInterfaces`.
- Registers them with DI.

**Constraint — plugins are not hot-unloadable.** External plugin DLLs are loaded into `AssemblyLoadContext.Default` (`PluginLoaderExtensions.cs`), which is non-collectible: once loaded, an assembly stays loaded for the lifetime of the process and the DLL file stays locked on disk. This is why uninstall does **not** delete the DLL directly — `PluginManager` renames it to `*.dll.deleted` (`File.Move(..., assemblyPath + ".deleted")`) and the loader skips `.deleted` files on the next startup; the actual removal happens on restart. Enabling/disabling a plugin is a DB flag, not a load/unload. Plugin code also runs at full host trust (no sandbox). If true hot-unload is ever needed, each plugin would have to load into its own collectible `AssemblyLoadContext` — a larger change than the current model warrants.

`Vora.Api/Extensions/PluginSettingsAdapter.cs` adapts the application-layer `ISystemSettingsRepository` to the plugin-facing `IPluginSettingsProvider`, so plugins can read/write their own settings without knowing about EF Core.

**Request providers** (`IRequestProvider`: Radarr, Sonarr) send a request with `SubmitRequestAsync` and answer `HasTitleAsync` (default `false`), whether the server already tracks a TMDB id: Radarr by `GET api/v3/movie?tmdbId=`, Sonarr by a `series/lookup` match with an `id` above 0. A title already there counts as sent, so a new request for it goes straight to `Processing` with that server assigned, and so does a `Pending` one when `RequestReconcileWorker` runs (two minutes after start-up, then hourly). A submit the server refuses because the title already exists (`MovieExistsValidator`, `SeriesExistsValidator`) also counts as sent.

`Vora.Application/Requests/RequestServerLookupAdapter.cs` implements `IRequestServerLookup` (declared in `Vora.Plugins.Interfaces`). Plugins that need to consume credentials owned by a different aggregate — most prominently the Radarr/Sonarr calendar providers — resolve `IRequestServerLookup` and ask for "calendar servers" by request-provider id (e.g. `radarr_requester`). This is how the calendar plugins share credentials with the Request Servers tab of External Connections (`/admin/external-connections/request-servers`); see the section on the `ProvidesReleaseCalendar` flag in `docs/database.md`.

## Seeding plugin settings from environment variables

`Vora.Application/Plugins/PluginSettingsEnvSeeder.cs` runs as a startup task (after database migrations, before workers). It reads `Vora:PluginSettings:<pluginId>:<settingKey>` from `IConfiguration` — env var form `Vora__PluginSettings__<pluginId>__<settingKey>` — and writes values into the database **only when the row is empty**. Once a value lives in the database, the seeder leaves it alone so admin-UI edits survive container restarts.

The seeder validates that `<pluginId>` matches a registered `IVoraPlugin.Id` and that `<settingKey>` exists in that plugin's `GetSettingDefinitions()` (or is the special `is_enabled` toggle). Anything else is skipped with a `WARN` log. Values are redacted from logs — only key names appear, so seeded API keys never end up in the in-app log viewer or the file sink.

User-facing docs and the full plugin/setting matrix live in the README's **Bootstrapping plugin API keys from environment variables** section.

## Writing a plugin

**Built-in providers** live inside the `Vora.Plugins` project. To add one: drop a new file under `Providers/<Source>/<Whatever>Provider.cs`, implement `IVoraPlugin` plus the relevant provider interface, and the loader picks it up automatically on the next build.

**External (third-party) plugins** are separate assemblies dropped into `<install>/Plugins/`. An external plugin project:

- References `Vora.Plugins` (and `Vora.Domain` only if entity shapes are required).
- Implements one or more of the provider interfaces.
- Builds to a `*.dll` placed under the `Plugins` folder the loader scans at runtime.

Plugin settings (API keys, endpoints) come through `IPluginSettingsProvider`. The settings UI on the admin pages reads/writes via `pluginAdminService` on the frontend, which calls the corresponding backend endpoint. New settings fields are declared by the plugin and surfaced generically — you don't have to hand-build admin UI for them.

### Server-wide metadata language

`IPluginSettingsProvider.GetMetadataLanguageAsync()` returns the admin's chosen metadata language (Admin → Settings → Core) as a **TVDB-style ISO 639-2 (3-letter) code** — e.g. `"eng"`, `"kor"`. Any metadata/artwork provider should read it so titles, overviews, and localized artwork come back in the admin's language instead of the item's original language. TVDB endpoints take the 3-letter code verbatim; for APIs that expect ISO 639-1 (2-letter, e.g. TMDB) call `Vora.Plugins.MetadataLanguageCodes.ToIso6391(code)` rather than re-deriving the table — adding a language to the admin dropdown then lights up every provider at once. Prefer skipping the extra translation call when the item is already in the target language (TVDB exposes `originalLanguage`), and always fall back to the original language when no translation exists. Built-in consumers: `TvdbMetadataProvider`, `TmdbMetadataProvider`, `TmdbArtworkProvider`.

### Setting definitions, required fields, and connection tests

A plugin declares its settings by returning `PluginSettingDefinitionDto`s from `GetSettingDefinitions()`. Each definition carries `Key`, `Label`, `Type` (`text`, `password`, `select`, …), `DefaultValue`, `Description`, `Options` (for `select`), plus two fields that shape the generic admin form:

- **`Required`** — renders a `*` on the label. It's a UI affordance for "you should fill this in"; it does not by itself block saving.
- **`Placeholder`** — greyed example text in the input (e.g. `https://radarr.example.com`).

Two plugin-level flags surface on `PluginVM` and drive admin UX:

- **`RequiresConfiguration`** (computed, not authored) — true when any `Required` definition has an empty `DefaultValue` **and** no saved value yet (`PluginManager.RequiresConfiguration`). The admin list uses it to badge plugins that are installed but not yet usable.
- **`ExternalConfigurationHint`** (`IVoraPlugin.ExternalConfigurationHint`, default `null`) — a short string for plugins whose credentials live elsewhere, so the settings form shows a pointer instead of empty fields. The Radarr/Sonarr **calendar** providers set this because their credentials come from Request Servers via `IRequestServerLookup` (see the `ProvidesReleaseCalendar` note in `docs/database.md`); they return no setting definitions of their own.

**Connection test.** A plugin that can verify its credentials implements `IPluginConnectionTest.TestConnectionAsync(settings, ct)` and returns `PluginConnectionTestResult.Ok(msg)` / `.Fail(msg)` (exceptions are caught and reported as a failure, 15s timeout). `PluginManager` sets `SupportsConnectionTest = plugin is IPluginConnectionTest`; when true, the admin form renders a **Test connection** button that POSTs the current (unsaved) field values to `POST /api/settings/plugins/{pluginId}/test` (AdminOnly) and shows the ✓/✕ message inline. Test against a cheap, auth-only upstream endpoint — the built-in providers (TMDB, TVDB, OMDb, Fanart, MDbList, Last.fm, Genius, SerpApi) each probe a lightweight authenticated call.

## Where plugin settings render in the admin UI

The `PluginSection` component in `components/Admin/Settings/PluginSettingsTab.tsx` renders one plugin's settings inline. It's exported so feature pages can mount it directly. The `FeaturePluginList` wrapper in `components/Admin/Features/FeaturePluginList.tsx` takes a list of plugin type names (matching the interface name without the `I` prefix and `Provider` suffix — e.g. `Discovery` for `IDiscoveryProvider`), fetches plugins, filters, and renders a `PluginSection` per match.

Each plugin category has a canonical home:

| Plugin type | Lives on |
| --- | --- |
| `Discovery`, `Theater` | Discover (`/admin/discovery`) |
| `Recommendation` | For You (`/admin/for-you`) |
| `Calendar` | Release Calendar (`/admin/release-calendar`) |
| `PodcastDiscovery` | Podcasts (`/admin/podcasts`) |
| `Artwork`, `Metadata`, `Ratings`, `FolderWatcher`, `LocalScanner`, `Chronology` | Libraries (TBD) |
| `CollectionSync` | Collections (TBD) |
| `OverlayEngine` | Poster Overlays (TBD) |
| `Request` | Request Queue (TBD) |
| `MediaWebhook` | External Connections → Webhooks (`/admin/external-connections/webhooks`) |
| `Lyrics`, `ListeningData`, `MusicMetadata` | Music (TBD) |

Categories marked TBD don't have a dedicated admin page yet, so their plugin settings are still reachable via the System Settings → Plugins sub-sidebar. That sub-sidebar filters out the homed categories automatically — when every category has a home, the section disappears entirely.

The **Plugin Management** page at `/admin/plugins` is a separate concern: it lists every installed plugin and lets admins upload, enable, disable, and uninstall whole plugin packages. It does not host per-plugin settings.

**Switching a plugin off** (its `is_enabled` setting, read through `PluginSwitch.IsPluginOnAsync`) stops the server calling it, not only listing it. A provider picker leaves it out (`PluginManager.GetPluginOptionsAsync`), and a library, collection or connection test that already names it doesn't call it either:

- **Ratings** (OMDb, MDbList, TMDB): a provider that's off is treated like one whose breaker is open (`MetadataFetchService`). Its slot isn't asked and keeps the score it has. The item is still marked checked for the slots that are on (`IMetadataFetchService.WantedRatingSlotsAsync`), and the ratings sweeps don't pick an item only for missing that slot (`SwitchedOffRatingsProvidersAsync`, passed to `GetMediaIdsMissingRatingsAsync` and `GetEpisodeIdsToRateAsync`). So a library rated by OMDb and MDbList, with MDbList off, doesn't spend OMDb lookups asking about its titles again every night. A library whose providers are all off asks nobody: its ratings pass finds nothing to do, or stops at its first title when forced. Switched back on, the slot fills in as titles come due: a title never checked at the next pass, a title checked while it was off once that check is 30 days old (`RatingsRecheckDays`), and any title at its next refresh.
- **Collection sync** (MDbList, Trakt, the AI list and theme): a collection whose provider is off isn't synced and keeps its titles (`CollectionSyncService`).
- **Chronology** (MDbList, Trakt, AI): a timeline whose provider is off isn't reordered; a Sync Timeline asked for while it is off fails with a message saying so, which the admin sees as a notification (`CollectionOrderingService`).
- **Test Connection** refuses while the plugin is off.

Each plugin has its own switch: switching off the plugin that holds a shared key (`SettingsFromPluginId`, e.g. MDbList's collection sync, whose key the Rotten Tomatoes providers use) stops that plugin's calls, not the others'. Release Calendar, For You and the music data sources read the switch as well; other kinds, such as metadata, artwork and subtitle providers, don't yet.

**An uploaded plugin's name** (`PluginManager.UploadPluginAsync`) is the last segment of the name the browser sent (split on `/` and `\`, so `../x.dll` or `C:\x\y.dll` can't climb out). It must end in `.dll` (any case), or the upload is refused as before. It is stored as `SafeFileName.Make` of that name; when that would lose the `.dll` (a device name such as `CON.dll`, a name over 200 bytes) the part before `.dll` is made safe instead. The path is resolved with `SafePathResolver.ResolveContainedFilePath` and the upload refused only if that finds nothing. Spaces, Unicode and punctuation are kept.

## Admin theme bundles (separate from code plugins)

Admin themes are NOT code plugins. They're folder bundles at `<install>/Themes/<theme-id>/` containing a `manifest.json` and an optional `assets/` directory. They have their own loader (`IThemeBundleLoader` in `Vora.Application.Themes`) and are deliberately kept outside `<install>/Plugins/` so the code-plugin loader's recursive `*.dll` scan never walks into theme assets.

Author guide: `docs/admin-theme-bundles.md`. Surface in the admin UI: **Admin → Server → Appearance** (`/admin/appearance`).

Theme authors don't need to write or compile C# — a bundle is just JSON + images. If you ever expand this to support compiled themes (with React-component slot overrides), that becomes a code plugin and lives in `<install>/Plugins/` like everything else; the contracts would go in `Vora.Plugins/Interfaces/` next to the existing provider interfaces.

## SerpApi showtimes: diagnosing an empty result

`SerpApiTheaterProvider` asks SerpApi for `engine=google` with `q="<title> showtimes <location>"` and reads the `showtimes` array off the response. Every failure path returns an empty list, and the client renders "No local showtimes found for this location" — which looks identical whether the key is missing, the quota is gone, or Google simply served a page without a showtimes block.

So each path logs its own reason. When the response parses but carries no `showtimes` block, the log names the blocks that *were* present (`ai_overview`, `knowledge_graph`, `organic_results`, …), which is what distinguishes "Google stopped returning showtimes" from a configuration problem. SerpApi also reports some failures as an `error` string inside a 200 response — quota exhaustion among them — so that is read and logged rather than being silently parsed as "no results".

**Only non-empty results are cached.** The 12-hour entry exists to protect a small monthly search quota, but caching an empty result meant a transient upstream failure persisted for 12 hours after it had recovered.

`max_theaters` is resolved **server-side**. The client sends neither `location` nor `maxTheaters`, so the endpoint falls back to `UserProfile.ShowtimesLocation` then the plugin's `default_location`, and the provider falls back to the plugin's `max_theaters`. The web client used to send a hardcoded `6` read from a `client_max_theaters_<profileId>` localStorage key that nothing ever wrote, which silently overrode whatever an admin had configured.

## TVDB session tokens

TVDB v4 authenticates with a session token obtained by `POST login`, stored in plugin settings as `tvdb_metadata:tvdb_token` and shared by `TvdbMetadataProvider` and `TvdbArtworkProvider`. **Tokens expire after about a month.**

All TVDB auth goes through `TvdbSession` (`Providers/Tvdb/TvdbSession.cs`); don't read `tvdb_token` or build a bearer request directly, and build the login body with `TvdbSession.BuildLoginBody` rather than serializing one inline.

**Two kinds of key, one login endpoint.** TVDB issues keys **per project, not per person** — individual users get a *subscriber PIN* instead, which is what replaced per-user keys. Vora ships no key: each install uses the one its owner registered at `thetvdb.com/api-information`, so nobody shares a rate limit and nothing key-shaped lives in the repo (see `docs/database.md` for why that rule exists).

- A **licensed** key authenticates alone: `{"apikey": "…"}`.
- A **user-supported** (free) key also needs a subscriber's PIN: `{"apikey": "…", "pin": "…"}`, from `tvdb_metadata:subscriber_pin`.

`BuildLoginBody` **omits the `pin` field entirely** when the setting is blank rather than sending `""` — TVDB rejects a login carrying an empty pin, so serializing it unconditionally would break every licensed key the moment the setting existed. That asymmetry is the whole reason the body is built in one shared place.

- **`GetTokenAsync`** renews the token when none is stored **or when it expires within a day** (it reads the JWT `exp` claim), and returns `null` rather than a stale token if login fails.
- **`SendAsync`** sends a request and, on `401`, renews once and retries — covering a token revoked before its expiry.
- Renewal is serialised by a lock and re-checks the stored token inside it, so parallel scan units that hit an expired token together log in **once**, and a caller whose token another caller already replaced just picks up the new one.
- A failed login is logged as a warning.

Before this, renewal happened only when no token was stored. When the stored token expired on 2026-09-10, every TVDB request got a `401`, each call site treated that as "no result", and nothing was logged: a whole TVDB library quietly stopped receiving metadata and artwork, and newly added shows were never matched.

