# Subtitles

How subtitles reach the screen: the subtitle strategy a play decision picks, and the route that serves text subtitles off the video path — its cache, the FFmpeg call, sidecar files, pre-extraction, provider downloads and client support. The rest of the playback path is in [`docs/streaming.md`](streaming.md).

## Subtitle strategies

`SubtitleStrategy` is one of three values, decided by the selected track's codec and by whether the client draws image subtitles:

| Value | When | How it reaches the player |
|---|---|---|
| `None` | no subtitle selected | — |
| `BurnIn` | image subtitle — `pgssub`, `hdmv_pgs_subtitle`, `dvd_subtitle`, `vobsub`, … (the full list is under Client support) | drawn onto the video by an FFmpeg `overlay` (below), which forces a video transcode |
| `DirectPlay` | text (`subrip`, `ass`, `mov_text`, …), or an embedded image subtitle the client draws (below) | text: WebVTT from the subtitle route, below. Image: the client selects it in the original file |

**A client that draws image subtitles** (Android TV, Fire TV, the desktop app) sends `rendersImageSubtitles: true` in its capabilities (`DeviceCapsDto`, stored on `ClientDevice`). An image subtitle survives only in the original file, because every HLS output, a remux included, is written with `-sn`. So `BestPathDecisionManager` first decides as if no burn-in were needed and keeps that decision **only when it is `DirectPlay`**. If anything else (bandwidth, codec, HDR, container, a quality pick, the streaming profile) makes it a remux or a transcode, it decides again exactly as before and burns the subtitle in, so a stream never drops a selected subtitle. A sidecar image subtitle (`.sub`/`.idx`) is not in the file the client plays and is always burned in. A missing or `false` value keeps the old behaviour. The decision says "Subtitle: The client draws the image subtitle (…) itself" when it does. `subtitleTrackPosition` on `/start` and `/decision` (and `embeddedPosition` on each track of the details page's parts) is the zero-based position among the file's embedded subtitle streams in stream order, sidecars left out; it is null for no subtitle, a sidecar and a burn-in. A client uses it to select the track, and to switch subtitles while it plays without a restart.

### Burn-in

`BuildFFmpegArguments` draws the picked image track with an `overlay` in `-filter_complex` and maps `[v]` instead of the source video:

```
[0:V]scale…,tonemap…[main];[0:S][main]scale2ref=…[sub][base];[base][sub]overlay=x=(W-w)/2:y=H-h:eof_action=pass:repeatlast=0[,upload][v]
```

It used to pass `-vf subtitles=`, which is libass and draws text only. FFmpeg refused every PGS or VobSub track ("Not yet implemented in FFmpeg, patches welcome"), so image burn-in never worked.

- **The overlay comes last**, after the scale and the HDR tone map, so the subtitle is drawn at the output size and in SDR colours.
- **The subtitle canvas is fitted, not stretched.** A PGS canvas is the disc's full frame. On a remux with the black bars cropped (1920×800 under a 1920×1080 canvas), stretching would squash the text, so `scale2ref` fits the canvas inside the frame keeping its shape, and the overlay pins it to the bottom centre where subtitles sit. Inside `scale2ref`, `iw`/`ih` are the **video's** size and `main_w`/`main_h` the subtitle's, which is also why its `force_original_aspect_ratio` can't do this. `scale2ref` is deprecated in FFmpeg 7.1 in favour of `scale=rw:rh`, which 6.x doesn't have; it still works.
- **An external VobSub is a second input.** `SubtitleInput` reads a `.sub` through its `.idx` when there is one, because the palette and canvas size live there. FFmpeg rebases every input to start at 0, which would pull a subtitle file's first line to the start of the video, so the file is opened with `-isync 0` to stay on the video's clock. It gets no `-ss` of its own: seeking both inputs hung FFmpeg, and `-isync` already applies the video's seek, so a line on screen at the seek point still shows.
- **An embedded line already on screen at a seek point is skipped.** Its packet lies before the seek, so subtitles resume from the next line.
- **Burn-in runs on the CPU**, so it is excluded from the full-GPU pipeline: GPU decode hands frames to system memory, and a GPU encoder gets them back after the overlay (`docs/hardware-acceleration.md`).
- `ImageSubtitleBurnInTests` draws a generated PGS box (`PgsSubtitleFile`) with a real FFmpeg and checks the pixels in each segment, for an embedded track and an external file, from the start and after a seek. They skip without FFmpeg on PATH; the PR check installs jellyfin-ffmpeg7, the FFmpeg the image ships, on Ubuntu 24.04 (Ubuntu 26.04's own FFmpeg 8.0 times them out).

### Which track plays when nobody picked one

`BestPathDecisionManager.PickAutomaticSubtitle` answers this, and only when the client asked for no track and nothing is remembered for the title — those always win. It follows the profile's **subtitle mode** and **subtitle language** (`docs/track-selection.md`). **Nothing turns on by itself except a forced track**: one in the subtitle language, else in the language of the audio that plays, else an untagged one (a forced track belongs to the audio it accompanies, so another dub's is never turned on). That is **Only forced**, and it is what a profile on Automatic gets. A track the file merely flags as default stays off, because Matroska counts a track without the flag as default and many files flag their first subtitle. **Default** is the profile choice that does follow the file's flags: the forced pick, else the first `IsDefault`. **Always** takes the full track in the subtitle language, **Off** takes none.

**Smart** adds the case no flag can express — audio in another language than the subtitle language. When the language that plays (the profile's audio language, a remembered one, or the default track's) differs, the pick becomes the best track **in the subtitle language**: the full one, then a forced one (a forced track carries only signs and lines in a third language, so on its own it leaves the dialogue untranslated), each with the SDH order the profile asks for (not SDH unless it prefers SDH); with nothing in that language, the forced pick. Otherwise Smart is Only forced. A profile on Automatic gets Smart when `ServerSetting.AutoEnableSubtitlesForForeignAudio` is on (off by default) and Only forced otherwise, and its subtitle language is `ServerSetting.MetadataLanguage`. Audio with **no language tag** keeps the forced pick (most untagged files are ordinary local rips, and reading untagged as foreign would subtitle half a library), and a subtitle with no language is never assumed to be the subtitle language.

Comparison goes through `MetadataLanguageCodes.SameLanguage`, which normalizes 2- vs 3-letter codes, region suffixes (`en-US`), bibliographic vs terminological codes (`ger`/`deu`), and the display names the ffprobe tag reader writes — `eng` is stored as `English`.

**Hearing-impaired is its own flag**, separate from forced: `disposition.hearing_impaired`, the `sdh`/`cc`/`hi` segment on a sidecar, the trait the provider reported on a download, or — since almost nothing sets the disposition — a title that says so (`SubtitleTraits.TitleSuggestsHearingImpaired`).

**The HLS output carries no subtitles at all** — `BuildFFmpegArguments` emits `-sn` unconditionally. Mapping an arbitrary subtitle stream into mpegts either errors or produces bytes no player renders, and Vora doesn't generate in-band WebVTT. Text subtitles are fetched separately, from the subtitle route.

`StartStreamResponse.SubtitleUrl` is kept on the DTO but **always null**; the client builds the subtitle URL from the session id and the track id it already has.

## The subtitle route

```
GET /api/streaming/sessions/{sessionId}/subtitle/{subtitleTrackId}.vtt
```

**`/start` never touches subtitles.** `StreamManager` has no extraction dependency at all, so there is no path by which starting a session can run FFmpeg. The client asks for a subtitle when it wants one, on its own request, and a slow extraction delays only that request.

The handler:

1. Resolve the session; **404 if it isn't the caller's own** (`session.UserId` against the account on the token). Subtitles are low-stakes, but an authenticated user shouldn't be able to read another user's session by guessing a session id.
2. Resolve the part and its source file — 404 if either is gone.
3. Find the track among the part's subtitle tracks **sorted by `StreamIndex`**, which gives both the absolute stream index and the 0-based ordinal. 404 if the id isn't on this part.
4. 404 if it is an **image** subtitle (`BestPathDecisionManager.IsImageSubtitleCodec`). Those burn into the video or the client draws them from the file; there is nothing to extract, and an empty VTT would be worse than saying no.
5. `GetOrExtractWebVttAsync`, then `Results.File(path, "text/vtt")` — or 404 if extraction produced nothing.

Everything that can't be served is a **404, never a 500**: a missing subtitle is a normal outcome, not a server fault.

### For a Cast receiver

```
GET /api/streaming/play/{sessionId}/subtitle/{subtitleTrackId}.vtt?t={playToken}
```

A Chromecast plays the stream on its own and cannot sign in, so the Android app hands it the subtitle by this address: the stream's `/play` address with `/subtitle/{id}.vtt` added and the same `?t=`. It needs no sign-in, only the **play token of that same session** (scope `play`, payload the session id, 4 hours like the video's); a token of another session or of another kind is a 404. Steps 2 to 5 are shared with the signed-in route, so it serves only text subtitles of the session's own file. It answers with `Access-Control-Allow-Origin: *` because the receiver reads text tracks by script from its own page; the token is in the address and no cookie or header is used, so this lets nothing else in. The token already plays the whole video, so the address gives a receiver nothing it could not already reach. `PlaySubtitleEndpointTests` pins it.

Step 4 is why `IsImageSubtitleCodec` is a shared static on `BestPathDecisionManager` rather than a second copy of the codec list. One list decides both whether a track burns in and whether it is extractable; two lists that drift would either burn a track in *and* offer a sidecar for it, or do neither.

### The cache

Keyed on **(`MediaPartId`, `SubtitleTrackId`)** — content, not session — at `{TranscoderTempDirectory}/subcache/{partId}_{trackId}_{fingerprint}.vtt`. The same file and track give the same VTT for every profile, device, and session, so it is extracted at most once and every later request is a file read. It lives in the server's own scratch space, never beside the media: the library is treated as read-only.

The **fingerprint** is a short hash of the source's size, its last-write time, and the track's stream index. It is in the file *name*, not in a sidecar record, so validity is structural: a source that changed, or a track that moved to a different stream index after a re-probe, resolves to a name that isn't on disk and is therefore a miss. Nothing has to remember to run a check.

An entry counts as a hit only if it exists **and is non-empty**. A zero-byte file is what a killed FFmpeg leaves behind, and treating it as a hit would serve an empty subtitle track forever.

Concurrent misses for the same key are serialized by a per-key `SemaphoreSlim`, and the cache is re-checked after taking the gate — so two clients selecting the same subtitle at once cause one FFmpeg run, and the second request returns the first one's output. After a successful extraction, any older fingerprint for that same (part, track) is deleted.

### The FFmpeg call

```
ffmpeg -hide_banner -loglevel warning -y -i <source> -vn -an -dn -map 0:<streamIndex> -c:s webvtt -f webvtt <output>   # embedded
ffmpeg -hide_banner -loglevel warning -y [-sub_charenc CP1252] -i <sidecar> -c:s webvtt -f webvtt <output>             # external
```

A **`.vtt` sidecar is copied**, not converted. Any other sidecar is converted with no `-map` — it has one stream and that stream is the subtitle. FFmpeg assumes UTF-8 and gives up on anything else, which legacy `.srt` files routinely are, so a failed first pass is retried as `CP1252` rather than leaving the track permanently unusable. The first pass deliberately names **no** encoding: guessing one for a file that is already UTF-8 corrupts it. Neither the encoding retry nor the embedded `0:s:N` retry runs when FFmpeg could not open the input at all (`Error opening input`, `InputCouldNotBeOpened`): no option fixes a file it cannot read. A sidecar with no text (zero bytes, or only byte-order marks, blank lines and padding: `SubtitleFileContent.HasText`) is never handed to FFmpeg; it fails at once with one "is empty" warning and gets the usual `.failed` marker. Failure warnings carry FFmpeg's own error lines, not its banner, cut to the last 2,000 characters.

An external **image** subtitle (`.sub`/`.idx`) has no text to convert and can only be burned in. `PlaybackDecisionVM.SelectedSubtitleExternalPath` carries the path so the burn-in opens the sidecar as a second input (see Burn-in); without it the transcode would look for the track inside the video.

- **`-map 0:<streamIndex>` is the absolute stream index**, the same form `BuildFFmpegArguments` uses for video and audio. `MediaSubtitleTrack.StreamIndex` is the stream's index in the file, not its position among subtitles. `0:s:N` means something different and would pick the wrong track whenever the subtitle isn't the Nth subtitle.
- **`-f webvtt` names the muxer explicitly** rather than letting FFmpeg infer it from the `.vtt` extension.
- **Fallback**: if that attempt *runs and exits non-zero*, it retries once as `-map 0:s:<ordinal>`. A timeout or a failed launch does not retry — that would buy a second 30-second wait inside `/start` on the way to the same answer. An exit-0-with-empty-output doesn't retry either; that usually means the track has no cues, which the other map form won't change.
- The ordinal **must** be counted in stream order. FFmpeg numbers `0:s:N` by ascending stream index, while `part.SubtitleTracks` arrives in whatever order EF materialised it. Taking the ordinal from the unsorted collection puts the retry on a different track than the user picked — the same wrong-track bug the fallback exists to fix.
- **`-vn -an -dn`** so nothing but the subtitle reaches the output. `-map` already selects it; these stop FFmpeg auto-selecting anything else on the way past.
- **Written to a unique `.tmp` in the cache directory and `File.Move`d into place** only on success, so a half-written file is never at the served name and a failed run leaves no zero-byte entry behind.
- Capped at **180 seconds** on demand. Extraction is I/O-bound — FFmpeg reads the whole container to collect interleaved subtitle packets, so a large remux is slow even though the output is a few KB. **Background pre-extraction** (`ExtractInBackgroundAsync`) gets `BackgroundTimeout(size)` instead: the file size at 20 MB/s, never under 180 s or over 2 h, because 4K remuxes on a busy disk routinely overran three minutes and failed on every pass. **An on-demand extraction belongs to the server, not the request**: it runs to that limit and is cached even if the client hangs up, and every request for the track meanwhile waits on the same run (one shared task per cache path; a request that goes away only stops waiting). Only shutdown (`ApplicationStopping`) stops it. A Roku gives up on a sidecar request after 30 s and retries once, and an extraction tied to the request was killed and restarted each time.
- A background extraction that still fails writes `{part}_{track}_{fingerprint}.failed` beside the cache. Later passes skip that track (`HasFailedInBackground`, logged as a count) until the fingerprint changes, i.e. the file is replaced, re-tagged or re-probed. A cancelled run writes nothing. The on-demand route ignores the marker and tries anyway; a success deletes it. `PurgePart` and the orphan sweep handle `.failed` files like `.vtt` ones.
- Logged at Information on both ends: start (source, part, track, stream index) and finish (elapsed ms, output bytes, cache path), plus the full argument list of each attempt.

### Sidecar subtitle files

A `MediaSubtitleTrack` is either **embedded** (a stream in the container, addressed by `StreamIndex`) or **external** (`ExternalFilePath` set — a file next to the video). Both are ordinary rows, so a sidecar is selectable, streamable, and pre-extractable exactly like an embedded track, and every VM that projects `p.SubtitleTracks` picks it up with no change.

Discovery runs in `MediaAnalyzerManager` and matches `{video base name}[.segments].{ext}` for `.srt`, `.ass`, `.ssa`, `.vtt`, `.sub`. The dot-separated segments give language (`en`, `eng`, `pt-BR`), `forced`, and `sdh`/`cc`/`hi`. The last sets `MediaSubtitleTrack.IsHearingImpaired` **and** still lands in `Title` alongside the language (`EN SDH`) — the picker prefers `Title` over `Language`, so a bare `SDH` would make two languages read alike.

The separator **must** be a literal dot: `Movie (2026) Part 2.en.srt` must not attach itself to `Movie (2026).mkv`, or a viewer gets subtitles that drift against the picture.

Three things follow from external tracks existing that are easy to get wrong:

- **Discovery runs before the probe-skip guard.** Dropping a `.srt` beside an unchanged video changes nothing ffprobe can see, so a pass gated on "did the file change" would never find it. A library analysis therefore starts with one folder pass (`CheckLibraryFilesOnDiskAsync`): one listing per folder, sidecars matched to each part with `IExternalSubtitleScanner.Match`, and `SyncExternalSubtitleTracksAsync` called only for parts whose sidecar set differs. Single-item analysis still discovers per part. `Match` leaves out a sidecar with no text (logged as ignored), so an empty `.srt` is never offered in the player, and one that was known before is dropped on the next pass.
- **Reconciliation is split.** `SyncMediaTracksAsync` matches embedded tracks by `StreamIndex` and now filters to `ExternalFilePath == null`; sidecars reconcile by path in `SyncExternalSubtitleTracksAsync`. Left together, an ffprobe pass would delete every sidecar — and throw first, since sidecars all share the default stream index.
- **The `0:s:N` ordinal counts container streams only.** External rows are excluded before indexing, in both the endpoint and the pre-extraction pass; counting them shifts every embedded ordinal after them.

An external track's cached VTT is fingerprinted against the **sidecar**, not the video, so re-saving the `.srt` invalidates it while the untouched video stays cached.

`SubtitleFormat` in `Vora.Domain.Enums` remains dead and unreferenced — the codec is a string, parsed from the file extension.

### Pre-extraction on scan

`ServerSetting.PreExtractSubtitlesOnScan` (**default on**, System Settings → Video Preview Thumbnails → Subtitles) warms the cache after a scan so the endpoint is a hit before anyone plays anything. It is **the only switch** for the feature and is fully independent of thumbnail generation — either can be on with the other off.

`ISubtitlePreExtractionManager` is its own job with its own triggers, deliberately not chained to the thumbnail step:

- **Library scan** — `RunFullLibraryWorkflowAsync` queues `QueuePreExtractLibrarySubtitles` as its own step. Queued rather than awaited: the pass parks while anything is transcoding, which must not hold a scan open. Progress counts only what this pass still has to extract (`Pre-extracting subtitles (4/1894)`): tracks already cached are skipped before the count is taken, so a pass resumed after a restart starts again from 1 against a smaller total.
- **Single-file ingest** (`QueueScanNewFile`) and **per-item Analyze** — queue `QueuePreExtractMediaItemSubtitles(itemId, name, libraryId)` right after analysis, which is the point at which the item's subtitle tracks are known.
- **Backfill** — `POST /api/metadata/subtitles/backfill` (admin) walks every video library and fills whatever is missing, so an existing library is warmed without a rescan. There is a button for it under the same settings card.

Throttling, because each extraction reads a whole container off the media disk:

- **Concurrency 1.** Every subtitle job shares one task-queue `resourceKey`, so no two run at once however many are queued.
- **Item requests fold into library passes.** A library pass on a large library runs for hours, and every item queued behind it used to sit there as its own pending task. Now:
  - While any library pass or backfill is queued or running, an item request becomes `QueuePreExtractLibrarySubtitles` for the item's library (or nothing, when a backfill that hasn't started will cover it).
  - A library pass that hasn't started picks the item up when it takes its list of tracks. A running one took that list when it started, so the request sets `rerunIfRunning`: the pass runs once more when it finishes, cheaply, since everything already extracted is skipped before the count.
  - Queueing a library pass (or a backfill that hasn't started) drops pending item tasks for that library (or all of them), without one `TasksUpdated` per task.
  - An item whose library isn't known (a task saved before this change) still queues on its own.
- **Yields to playback.** Before each file the pass polls `ITranscodeService.GetActiveTranscodeCount()` and waits while anything is transcoding (15s backoff, 30-minute ceiling before it proceeds anyway). This is server-wide rather than per-drive — a transcode can't be mapped back to a library cheaply, so the conservative reading is the one implemented.
- Honours the task's cancellation token, so a shutdown or an admin cancel stops it between files.

Only **text** codecs are extracted. Image subtitles (`hdmv_pgs_subtitle`, `pgssub`, `dvd_subtitle`, `vobsub`) are skipped — they burn into the video and have no sidecar. The classification is `BestPathDecisionManager.IsImageSubtitleCodec`, the same list the burn-in decision uses.

### Find Subtitles (provider plugins)

Online subtitle search is a **swappable provider plugin**, the same shape as metadata and ratings: `ISubtitleSearchProvider` in `Vora.Plugins.Interfaces`, registered in `PluginLoaderExtensions.PluginProviderInterfaces`, configured through the ordinary plugin-settings mechanism. `OpenSubtitlesSubtitleProvider` is the built-in implementation.

`SubtitleSearchManager` picks the active one from `ServerSetting.SubtitleSearchProviderId`, **but only while that provider is actually configured** — otherwise it falls through to any installed provider that is. An admin who names a plugin and never enters its key would otherwise hide a second one that works.

```
GET  /api/media/{id}/subtitles/search?languages=en,es   → results
POST /api/media/{id}/subtitles/download {providerFileId, language}
```

Both are authenticated, both **403 for an account without subtitle downloads** (`canSearchSubtitles`, `docs/users-and-access.md` → Subtitle downloads; `/api/server/features` then answers `subtitleSearch` false for it), and both **404 when no provider is configured**. An empty list would read as "this title has no subtitles"; a 404 says the feature is not on.

**OpenSubtitles supports two authentication modes**, one source either way, chosen by the `auth_mode` plugin setting (default **API key only**):

- **API key only** — the `Api-Key` header on every request, no sign-in. Downloads bill to the shared anonymous quota.
- **Account** — `POST /api/v1/login` with the key returns a JWT **and a `base_url`**, which can be a different host for a VIP account; later calls go to that host carrying `Authorization: Bearer` *alongside* the key. The token is cached in memory and re-obtained automatically on a 401, so an expiry never looks like the feature breaking at random. Neither the password nor the token is ever logged, and a failed sign-in logs the status only — the body echoes the credentials back.

All five settings seed from the environment like any other plugin's — `Vora__PluginSettings__opensubtitles_search__<key>` for `api_key`, `auth_mode`, `username`, `password`, `default_languages` (see the README matrix). `auth_mode` is matched on containing "account", so both the plain word and the dropdown's own label work; anything else stays on the API key.

Account mode with a blank username or password **falls back to API-key-only with a warning** rather than failing: the anonymous quota still works, and taking the whole feature down over a half-finished settings page helps nobody.

Quota is not a single signal. OpenSubtitles refuses with a 406, a 429, *or* a 200 whose body carries `remaining: 0` and no `link`, so all three are read as out-of-downloads and raised as `SubtitleProviderException` — which the global handler turns into a **429 with the provider's own wording**, so a viewer sees "download limit reached" instead of a generic failure. `remaining: 0` *with* a link is the last allowed download, not a refusal.

Availability is exposed as `FeatureFlagsVM.SubtitleSearch` so the clients hide the UI — the web player shows a **Find subtitles online** entry under the subtitle picker only when the flag is true, and hides rather than disables it, since a button that can only fail is worse than no button. A download refreshes the track list, selects the new track, and sideloads it through the existing `<track>` path: no restart, no new delivery code. The flag is **read-only and derived** — it is absent from `UpdateFeatureFlagsRequest`, because it follows the plugin: an admin turns it on by entering an API key, not by flipping a switch.

**A query is built from the item, not the row.** An episode searches on its *series* title plus season and episode numbers — a provider matching on an episode's own title finds nothing — and an external id is preferred over a title, because a fuzzy title match is where wrong-film subtitles come from.

The id an episode carries is the **show's**, since episodes hold none of their own, and OpenSubtitles takes a series id as **`parent_imdb_id` / `parent_tmdb_id`**. Sent as a plain `imdb_id` it is read as the episode's own id, matches nothing, and every TV search returns empty with no error to explain it. Movies send the plain form.

**A refused search is not an empty one.** A non-success answer from the provider raises `SubtitleProviderException` rather than returning zero results, so a rejected API key reads as a rejected API key instead of "this title has no subtitles". `VoraGlobalExceptionHandler` maps quota exhaustion to **429** and any other provider failure to **502**, keeping the provider's own wording in `detail` (it survives the usual 5xx redaction), and the player shows that text. The most common misconfiguration — pasting the JWT that `/login` returns into the API Key field, instead of the short consumer key — is detected by shape and named explicitly, both here and in Test Connection.

**Downloads land in the server's store, never beside the media**, at `{StoragePaths:Subtitles}/{shard}/{mediaItemId}/{trackId}.vtt`. The library is read-only. The bytes are converted to WebVTT once, on the way in, so the delivery endpoint later serves them as a straight copy — the staged file keeps the source's real extension, because FFmpeg picks its demuxer partly from that, and is named `{trackId}.download.{ext}`, so it is never the stored file. It used to be `{trackId}.{ext}`, which for a provider that already sends `vtt` *is* the stored path, and removing the staged file then deleted the subtitle the new track pointed at.

`StoragePaths:Subtitles` was added after most servers were deployed, so **unset is the normal case** and resolving it to `AppContext.BaseDirectory` is wrong: in Docker that is `/app/subtitles`, part of the read-only image. `SubtitleStorePath.Resolve` falls back beside a directory the deployment already mounts and persists (the parent of `VideoThumbnails`, `CustomArtwork`, …), so an existing server gains the feature with no compose change.

**Deleting an item takes its downloads with it.** Everything fetched for one item shares a directory under the store, so `PurgeItemAsync` removes that directory as well as the derived cache. Clearing only the cache left the originals on disk permanently, referenced by nothing.

**The store is checked before the download, not after.** `POST /download` spends a quota unit the moment it is called, so an unwritable directory discovered afterwards burns one of the day's allowance and leaves nothing behind. An unwritable store is reported as a configuration problem naming the path, not as an unhandled 500.

The result is an external `MediaSubtitleTrack` with `IsDownloaded = true`, which makes it selectable through the machinery already described — and that flag matters: sidecar reconciliation matches by path against what is on disk next to the video, so a downloaded track must be **excluded from `SyncExternalSubtitleTracksAsync`** or every scan would delete it.

### Retention and invalidation

**Nothing is evicted by age or size.** Once extracted, a VTT is kept indefinitely — the point of pre-extraction is that unchanged media is never read twice. Invalidation is driven entirely by the content changing, in two layers:

1. **The fingerprint** (above) makes a stale entry a miss by construction, on both the pre-extraction skip check and the on-demand endpoint. They use the same check, so neither can serve a VTT the other would consider stale.
2. **Identity purges.** `MediaAnalyzerManager` purges a part's cached subtitles when it re-probes that part — which only happens for a new or changed file, and covers a track being dropped from the file. `MediaManager.DeleteMediaAsync` purges an item's parts before the row goes. And because deletions can bypass that path (a dedupe merge dropping a part, a library deleted and re-added, a database rebuilt), **every library pass and the backfill first sweep orphans**: any cache file whose part id is not among all live `MediaPart` ids (`GetAllMediaPartIdsAsync`, across every library) is removed. QA had 3,523 such files (235 MB) after its database was rebuilt, kept because only the manual backfill swept.

### Client support

The web player fetches the route and sideloads the result. Two things shape how:

- **The route needs the auth header**, so `<track src>` can't point at it — a native track load sends no headers and 401s. `streamingService.fetchSubtitleVtt` GETs it through `apiClient` as a Blob and hands the `<track>` an object URL, cached per session + track and revoked when the session ends.
- **Subtitles have their own control.** A CC button beside the gear opens `SubtitleTracksPanel`; **Quality & tracks is video and audio only**. The subtitle panel is **instant-commit** — no Apply — because a text subtitle is cues attached to the playing element and nothing needs confirming. The CC button is hidden entirely when the active part has no subtitle tracks and no provider could fetch one.
- **Cues are lifted off the bottom edge.** The browser positions cues against the `<video>` *element*, not the picture inside it, and the player fills the viewport with `object-contain` — so the default placement lands the text in the black bar below the picture, on top of the transport controls. That is the normal case, not an edge one: a scope film hard-matted into a 16:9 frame produces it every time. `utils/subtitleCuePlacement.ts` sets a negative `line` on cues that carry no position of their own, and leaves deliberately-positioned cues alone.
- **Picking a text subtitle doesn't restart the stream.** `GlobalVideoPlayer` keeps exactly one sideloaded `<track>` and swaps its source; the video keeps playing. Only a video/audio change, or adding or dropping a burn-in subtitle, still goes through `changeStreams`. A text subtitle is never sent to `/streaming/start` either — it's attached after playback begins, so a cold extraction can't delay the play request.

Codec classification is duplicated client-side in `utils/subtitleKind.ts` and **must agree with `BestPathDecisionManager.IsImageSubtitleCodec`**: a codec the server burns in but the client thinks is text renders the subtitle twice, and the reverse gives a stream restart and no subtitle at all. `SubtitleCodecParityTests` holds a copy of the client list and fails if the server stops recognising anything in it, because the drift is otherwise invisible until a viewer hits one of the codecs.

The image list is `pgssub`, `hdmv_pgs_subtitle`, `pgs`, `dvd_subtitle`, `vobsub`, `dvb_subtitle`, `dvbsub`, `xsub`. The broadcast formats matter for DVR recordings, which is where they turn up.
