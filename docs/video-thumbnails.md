# Video preview thumbnails

Scrub-bar preview thumbnails for the video player, analogous to Plex's hover thumbnails. Each cut of a title gets a few WebP **sheets** of tiles; the WebVTT cue file that places each tile is built on request from the part's database fields. Generation runs as a daily background pass; only libraries with the "Enable video preview thumbnails" checkbox turned on are processed, and only items in video-bearing libraries (Movies, TV, HomeVideos).

## Storage

Configured via `StoragePaths:VideoThumbnails` (env var `StoragePaths__VideoThumbnails`); in Docker it lives at `/app/data/video-thumbnails` under the existing `./Vora-data:/app/data` volume so the cache survives container rebuilds. **No new Docker volume is required.**

**Unset is a normal case**, because the install examples did not list this path. Every storage folder is resolved by `StorageRoots` (`Vora.Application/Settings`):

1. a path that is set is used as given;
2. one that is not set goes beside the paths that are set (`StorageRoots.DataFolder`, the parent of `CustomArtwork` and its siblings), under the name `docker-compose.yml` uses (`video-thumbnails`, `custom_artwork`, `original_artwork_cache`, `users`, `plugins`, `iptv/epg_cache`, `iptv/dvr`, `logs`, `backups`, `dp-keys`, `subtitles`);
3. with nothing set, the data folder is `<app>/data`, which the image ships and the install instructions mount.

So one path is enough to place all the others: `StoragePaths__CustomArtwork=/config/artwork` puts thumbnails in `/config/video-thumbnails`, and with nothing set they are in `/app/data/video-thumbnails`.

**No storage folder is ever placed directly in the app folder.** In Docker that is `/app`, which the server's user cannot write to; only `/app/data` and `/transcode` are handed to it at startup. The old defaults (`<app>/Storage/CustomArtwork`, `<app>/Users`, `<app>/Plugins`, `<app>/video-thumbnails`, `<app>/logs`, …) are gone: sixteen classes each had their own copy, and none of them could work in the container. A server that mounted a volume at one of those old locations instead of setting the path has to set the path. **Never compute a storage default inline.**

At startup `CheckStorageFoldersAsync` logs where every folder is and runs `StorageFolderCheck.FindUnwritable`, which creates each folder and writes a probe file. A folder that fails is logged as an error and raised as an admin alert naming the setting.

`VideoThumbnailStorageService` is a constructor dependency of `MediaManager`, so its constructor **must not throw**: when it did, an unwritable folder took every media details and library page down with it. It now logs an error and thumbnail generation fails on its own. The global exception handler also answers a file-system "permission denied" (`UnauthorizedAccessException` wrapping an `IOException`) with 500, not the 403 it gives a caller who is not allowed, so the web app reports a server error instead of "you don't have access".

Per-item directory, sharded by the first two hex chars of the GUID, with **one sprite set per cut** stored under the owning ("source") part's id:

```
<root>/<shard>/<mediaItemId>/
  <sourcePartId>/
    sheet-0.webp      # COLS × rows tiles at WxH each, about 16 MB decoded at most
    sheet-1.webp      # …the last sheet holds only the rows it needs
  .version            # short hash of the settings used at generation time
```

Thumbnails are **per media part**. At generation the item's parts are grouped into *cuts* by runtime (±5s; a part with no recorded runtime has it measured with ffprobe first when the item has more than one part, so two versions of one cut never make two sprites for want of a runtime): parts in the same cut share one sprite (generated once from the group's representative), and a part whose runtime differs by more than the tolerance — a genuinely different edit — gets its own. Each `MediaPart` records `ThumbnailSourcePartId` (the part that owns its sprite files, itself or a same-runtime sibling) plus the sprite metadata copied from that source. So a 1080p + 4K of the same cut store **one** sprite referenced by both, while a theatrical vs extended pair store two. After a successful pass `RemoveSpritesExcept` deletes every part folder of the item that no part's `ThumbnailSourcePartId` names, and the item-level `sprite.webp` / `thumbnails.vtt` of the old layout: a regrouping (a new version that sorts first, a runtime measured for the first time) used to leave the sprite it replaced on disk for good, about 2% of the thumbnails on the QA server. The `.version` file is a hash of `(interval, width, height, jpegQuality, columns)`; the manager compares it against the item-level `MediaItem.VideoThumbnailSpriteVersion` (still the coverage/target aggregate) to decide whether the artifacts are current.

### Sheets

One sprite per cut decoded whole on the player: a 2 h film at 320 × 180 was 166 MB of pixels, which a Roku or a Fire Stick can't hold, and WebP stops at 16383 px a side (`SpriteSheets.WebpMaxSide`). So a cut is cut into sheets (`SpriteSheets`, `Vora.Application/Thumbnails`): the configured columns wide (fewer when `columns × width` passes 16383), and `clamp(2048² / (columns × width × height), 1, 16383 / height)` rows tall, so a sheet is about 16 MB decoded. At the defaults (160 × 90, 10 columns) that is 29 rows, 290 tiles, 48 min a sheet; at 320 × 180, 7 rows. A player loads only the sheet under the scrub position and keeps two or three.

The version seed is `v3-sheets`. An item still on `v2-webp` (`LegacySpriteVersion`) is **split, not regenerated**: `SplitIntoSheetsAsync` cuts each source part's `sprite.webp` into sheets with one FFmpeg run (`split` + `crop`, or a plain copy when it is one sheet), then stamps the item and parts with the new version. At startup `QueueScrubSheetSplitAsync` queues **Split Scrub-bar Thumbnails into Sheets** (`QueueSplitVideoThumbnailSheets`) when any item needs it, and `RunSingleAsync` splits too before it would regenerate. A title with **no version** is split the same way when its sprites still fit its files (`SpriteStillFitsItsFile`: every part has a source sprite, the tile size and interval match the settings, and the tile count covers the part's recorded length to within one tile): analysis clears the version when it thinks a file changed, and a tag edit once did that to about 4,400 titles whose pictures had not changed (`docs/analysis-and-markers.md`). Anything else with no version is made again as before. An item whose sprite is missing is left for the next pass to make. Until it is split, a part folder's `sprite.webp` + `thumbnails.vtt` are served as before.

## Server-wide settings

All in `ServerSetting` (admin UI: System Settings → Core → Thumbnails → **Video Preview Thumbnails**):

- `VideoThumbnailGeneration` — `DetectionTrigger` (the same enum analysis's `RunDetections` uses), default `Never`. Controls when generation runs **automatically**: `OnAddition` generates right after a scan adds files, `OnSchedule` runs the nightly pass, `OnAdditionAndSchedule` both, `Never` neither. A manual per-item/library **Regenerate** (`forceOverride`) always runs regardless. Gated in three places, mirroring analysis: `ScheduledJobWorker` skips the nightly enqueue unless the setting includes schedule; the addition paths queue a pass only when `WantsAdditionThumbnailsAsync` (library on, video type, setting includes addition) says so; and `VideoThumbnailManager.TriggerLibraryThumbnailGenerationAsync` re-checks both flags defensively.
- `VideoThumbnailScheduleTime` — `TimeSpan`, default `04:00`. Daily run time (only used when `VideoThumbnailGeneration` includes schedule). Mirrors the `DetectionScheduleTime` pattern.
- `VideoThumbnailIntervalSeconds` — seconds between captured frames, default `10`.
- `VideoThumbnailWidth` / `VideoThumbnailHeight` — tile size, default `160 × 90`.
- `VideoThumbnailJpegQuality` — **Image Quality** in the UI: a qscale (2–31, lower = better) mapped to WebP quality by `SpriteSheets.WebpQuality` (`(31 − q) / 29 × 100`), default `9` = WebP 76, which looks the same as higher settings at scrub-bar size and keeps files small.
- `VideoThumbnailSpriteColumns` — tiles per row in a sheet, default `10`.
- `VideoThumbnailConcurrency` — how many items the sprite pass decodes at once, default `2` (clamped 1–16).
- `VideoThumbnailUseHardwareDecode` — default `true`. Whether the sprite pass decodes on the GPU. It only takes effect when the global `UseHardwareAcceleration` (Transcoding tab) is on, so the FFmpeg command uses `-hwaccel` only when **both** are true. Turn it off to keep thumbnail generation on the CPU and leave the GPU for playback transcoding or other apps (e.g. Tdarr) — it does **not** bump the sprite-version hash, so toggling it never triggers a regeneration.

Changing any of the geometry/quality values above bumps the sprite-version hash, so the next scheduled pass regenerates affected items (locked items still skip). Concurrency and the hardware-decode toggle do not.

## Per-library opt-in

`MediaLibrary.EnableVideoPreviewThumbnails` (existing flag). The UI checkbox is hidden for Music, LiveTv, and any non-video MediaType; `LibraryManager.CreateLibraryAsync` and `UpdateLibraryAsync` also coerce the value to `false` server-side for those types, so a stale client can't enable it.

When the flag flips `true → false`, `LibraryManager.UpdateLibraryAsync` calls `QueueRemoveLibraryVideoThumbnails`: it cancels the library's **Generate Video Thumbnails** task (queued or running — a running *Regenerate all* ignores the flag) and queues **Remove Video Thumbnails: <library>** on the same `LibraryMaintenanceKey`, so `PurgeLibraryThumbnailsAsync` runs only after any running pass has stopped, and off the save request. **Delete thumbnails** on the coverage card (`POST /api/libraries/{id}/thumbnails/remove`) queues the same task without changing the setting, so with thumbnails still on the next daily pass makes them again (the confirmation says so). The task sends `LibraryUpdated` when done, which the coverage card reloads on. Like turning the setting off, it deletes locked items' thumbnails too and leaves the lock as a do-not-regenerate flag.

## Per-item state

On `MediaItem`:

- `LastVideoThumbnailGenerationAt` — UTC timestamp of the most recent successful run.
- `VideoThumbnailSpriteVersion` — the hash used when this item was generated.
- `VideoThumbnailSpriteCount`, `VideoThumbnailIntervalSeconds`, `VideoThumbnailSpriteColumns`, `VideoThumbnailWidth`, `VideoThumbnailHeight` — what was actually produced (the API doesn't currently surface these, but they're available for future scrub-bar density tuning).

## Lock semantics

`LockedFields["Thumbnails"]` follows the same `LockableEntity` pattern as `LockedFields["Markers"]`. When present, both the scheduled pass and admin "Regenerate thumbnails" skip the item until the lock is removed. Exposed via:

- `IMediaRepository.AreThumbnailsLockedAsync(Guid)` / `SetThumbnailsLockedAsync(Guid, bool)`
- `GET / PUT /api/media/{id}/thumbnails/lock` (admin only)

## Generation pipeline

`FFmpegVideoThumbnailGeneratorService` runs a single FFmpeg invocation per video:

```
ffmpeg -y [<GPU decode flags>] [<cover -discard>] -skip_frame nokey -i <input>
  -vf "fps=1/<interval>,scale=W:H:force_original_aspect_ratio=decrease:flags=fast_bilinear,
       pad=W:H:(ow-iw)/2:(oh-ih)/2:color=black,
       tile=COLSxROWS_PER_SHEET"
  -an -sn -c:v libwebp -quality <0-100> -preset picture
  -f image2 -start_number 0 <partDir>/.building/sheet-%d.webp
```

`tile` emits a sheet each time it fills, and pads the last one with black; `TrimLastSheetAsync` crops that one to its real rows. `PublishSheets` then deletes the folder's old sheets and any `sprite.webp` / `thumbnails.vtt` / `sprite.jpg`, and moves the new sheets in. The scale + pad chain ensures every tile is exactly W × H even when the source aspect ratio differs (letterboxed with black). Frame count is `ceil(duration / interval)`. Source duration comes from `ffprobe -show_entries format=duration`.

- **`-skip_frame nokey`** (an input/decoder option, so it precedes `-i`) makes the decoder emit keyframes only — the `fps` filter still yields one tile per interval from the nearest keyframe, so the grid and WebVTT cues are unchanged, but the dominant cost of fully decoding B/P frames disappears. An open-GOP encode (x264 `open-gop`, seen on Tdarr re-encodes) has one IDR frame at the start and marks recovery-point I-frames as keyframes after it; decoded on their own those give no picture at all (`illegal short term buffer state`), so FFmpeg exits 0 with no sheet. When the keyframe passes write no sheet the service decodes every frame, on the GPU first when there is one, then in software (`SpritePasses`). That costs a full decode only for such files.
- **GPU decode flags** (`-hwaccel cuda` on NVIDIA, `-init_hw_device vaapi=…` + `-hwaccel vaapi` on Intel and AMD, from `HardwareArguments.InitAndDecode`) are added only when the global `UseHardwareAcceleration` **and** the per-feature `VideoThumbnailUseHardwareDecode` toggle are both on, and only for the GPU the hardware setting resolves to (`docs/hardware-acceleration.md`). If a GPU decode pass fails on a codec or profile the GPU can't handle, the service retries the same command in software so one quirky file never blocks the library.
- **`libwebp`** output is ~25–35% smaller than JPEG at equal quality. The stored quality is an FFmpeg qscale (2 = best … 31 = worst) mapped to libwebp's 0–100 scale, so the one admin setting keeps its meaning.

### Cover images

A file can carry its poster as an extra video stream: a Matroska attachment (ffprobe flags it `attached_pic`), or a real one-frame `mjpeg`/`png` track, which is what a remux from MP4 leaves behind. Left to itself, FFmpeg decodes the video stream with the most pixels (the default flag is worth 5,000,000), so a 2000×3000 cover track beats a 720p episode. The `fps` filter then emits no frame, FFmpeg exits 0 without writing a file, and the item raised "Video preview thumbnails failed" on every pass.

Two helpers keep covers out:

- **`CoverImageStreams`** (`Vora.Infrastructure/Analysis`) reads ffprobe's stream list. A video stream is a cover when it is an attached picture, or when it uses a still-image codec and the file also has moving video. `ProbeIgnoreArgumentsAsync` turns the covers into `-discard:<index> all` input options, placed before `-i`. The sprite pass, the fallback still (`ExtractFrameAsync`) and the marker detection pass (`AnalyzeSilenceDetectionsAsync`) all add them. It is `-discard`, not `-map`, because that leaves FFmpeg's audio selection alone, which the detection pass relies on.
- **The file probe** (`RunFFprobeAsync`) does not record covers as `MediaVideoTrack` rows. Rows written before that stay until the file is probed again, so anything choosing or listing video tracks goes through **`CoverImageTracks`** (`Vora.Application/Media`): `Without` for a list, `MainVideoTrack` for the one to describe. The playback decision, the media details response, dedupe scoring and poster overlay badges use it.

A file whose only video stream is Motion JPEG is still a video. `CoverImageVideoFileTests` builds a 720p file with a larger cover track using real FFmpeg and runs the sprite, still, probe and black-frame paths against it.

### Failure handling

A per-item ffmpeg failure never aborts the batch — `GenerateManyAsync` runs items in parallel scopes and `RunSingleAsync` catches the exception, logs it, and moves on (cancellation is rethrown, not swallowed). Two things make a broken source visible instead of silent:

- On generation failure (commonly a **corrupt/unreadable file** — e.g. ffmpeg misdetecting an MKV as raw audio, so there's no video stream) the item is skipped, an `Error` is logged with the file path, and a **deduplicated** `AdminNotification` (severity `Warning`, title "Video preview thumbnails failed") is raised naming the file to fix. Dedupe is keyed on the item id (`{"thumbnailFailure":"<id>"}`) so a permanently-broken file surfaces **one** actionable alert rather than a fresh one on every scheduled pass until the admin clears it.
- The "no media file path on record" early-return, previously silent, now logs a `Warning` — so an item that shows as missing coverage with no error is explained.

A failed item keeps no version marker, so it stays in the target list and is retried on the next pass (once the file is fixed, it succeeds and the alert stops).

### The cue file

No cue file is stored. `VideoThumbnailReader` builds it from the source part's tile count, columns, size and interval (`MediaRepository.GetThumbnailSourceAsync`), in one of two forms:

```
00:00:10.000 --> 00:00:20.000
thumbnails.jpg?sheet=0#xywh=160,0,160,90     ← ?sheets=true: x,y on that sheet

00:00:10.000 --> 00:00:20.000
sprite.webp#xywh=160,0,160,90                ← otherwise: x,y on the whole sprite
```

A sheet's size is its grid: `columns × width` wide, its rows × height tall (the last is shorter).

## Scheduling

`ScheduledJobWorker` checks the schedule on its existing 5-minute timer. When `VideoThumbnailGeneration` includes schedule (`OnSchedule`/`OnAdditionAndSchedule`), `timeOfDay >= VideoThumbnailScheduleTime`, and we haven't run today, it queries `ILibraryRepository.GetAllProjectedAsync` for libraries that have the checkbox on **and** a video-bearing `Type`, and enqueues `ITaskQueueManager.QueueGenerateLibraryVideoThumbnails` for each.

When `VideoThumbnailGeneration` includes addition (`OnAddition`/`OnAdditionAndSchedule`), new items get thumbnails from their own **Generate Video Thumbnails: <library>** task. It is queued as the last step of the post-scan **Analyze Library** task — sharing `LibraryMaintenanceKey`, so it starts after analysis has recorded the runtimes cuts are grouped by — and by every watcher single-file ingest and per-item **Scan**, after that file's own analysis. There is **one task per library** (dedupe `library-thumbnails:{id}`): Addition, Schedule, Manual (*Regenerate missing*) and Force (*Regenerate all*) merge as `LibraryThumbnailReason` flags the task reads when it starts, so a nightly task waiting in the queue can't swallow a scan's request; a request while a pass runs gets one follow-up pass, because the running one chose its items when it started; cancelling drops the pending reasons. The addition pass is **never** forced, so a rescan can't kick off a whole-library re-encode. A forced pass saves when it was asked for and, after a restart, only redoes items generated before that (`docs/task-resume.md`). When file analysis re-probes a part whose file **changed** (it had been analyzed before), or a part with **no sprite of its own** (a newly added version), it nulls the part's and the item's `VideoThumbnailSpriteVersion` so the next pass regenerates it; a first analysis of a part that already has a sprite leaves it alone, so a thumbnail pass that ran before the scan's analysis isn't redone. DVR recordings are explicitly out of scope.

## API surface

Authenticated client endpoints (any logged-in profile with access to the library):

- `GET /api/media/{id}/thumbnails.vtt?partId={partId}&sheets=true` — the cue file for the requested part's cut (resolves `ThumbnailSourcePartId`); omit `partId` for a stable representative. Without `sheets=true` it is the whole-sprite form released clients read.
- `GET /api/media/{id}/thumbnails.jpg?partId={partId}&sheet={n}` — one sheet (404 past the last). Without `sheet` it is the whole sprite released clients load: sheet 0 when there is one, else the sheets joined by FFmpeg `vstack` into one WebP piped back (`StitchSheetsAsync`), or 404 when that would pass 16383 px (past 5 h at the defaults). The player derives `partId` from the video track being streamed.
- Both send an ETag from the file's time and form, and `Cache-Control: public, max-age=86400`. A client asking a server from before sheets gets cues with no `sheet=` and loads the whole sprite, so the contract is: read `sheet=(\d+)` from the cue's image, fetch `thumbnails.jpg?sheet=N` when there is one, else `thumbnails.jpg`.

Admin endpoints (`AdminOnly`):

- `POST /api/media/{id}/thumbnails/regenerate` — queues a single-item regen (forces override). Looks up `MediaItem.Title` first so the Background Tasks list shows `Generate Video Thumbnails: <item title>` instead of a raw GUID.
- `POST /api/libraries/{id}/thumbnails/regenerate` — queues a library-wide regen. Same name-lookup treatment via `ILibraryRepository.GetProjectedByIdAsync(id, l => l.Name)`.
- `GET /api/libraries/{id}/thumbnails/coverage` — returns `{ total, withThumbnails }` filtered to Movies + Episodes only.
- `GET / PUT /api/media/{id}/thumbnails/lock` — read/toggle the `LockedFields["Thumbnails"]` flag.

## Player integration

`GlobalVideoPlayer` calls `useVideoThumbnails(mediaItemId, serverId)` from `components/Player/VideoScrubThumbnails.tsx`. The hook:

1. Fetches `thumbnails.vtt?partId&sheets=true` with the Authorization header.
2. Parses cues into `{ start, end, x, y, w, h, sheet }`.
3. Fetches each sheet the cues name as a Blob and makes an object URL for it (`<img>` and CSS `background-image` don't send Authorization headers).
4. Returns `{ available, cues, width, height, imageFor(cue), wholeSprite(), findCue }`. Binary search on `findCue`. Vora Desktop's mpv takes one image, so `DesktopPlaybackHost` uses `wholeSprite()` (`loadWholeSprite`: the old cue form and `thumbnails.jpg`).
5. Subscribes to the `VideoThumbnailsReady` SignalR event — if the currently-playing item finishes generation, the hook re-fetches without a refresh.

`<ScrubThumbnail>` renders a `position: fixed`, pointer-events-none tile above the progress bar at `barRect.top - height - 14`. Background-position uses the cue's `x,y` to expose the right slice of the sprite. Hover/leave handlers on both the maximized and minimized scrub bars feed it `hoverPercent` and the bar's `getBoundingClientRect`.

Live TV and DVR contexts are excluded from the hook (`playbackContextType !== 'LiveTv' && !== 'Dvr'`).

## Admin UI

- **System Settings → Core → Thumbnails → Video Preview Thumbnails** — schedule time, interval, width, height, image quality (with its WebP value), columns. Changing a size or quality makes every title's thumbnails again.
- **Manage Library** — `ThumbnailCoverageCard` shows `total / withThumbnails / missing`, plus a "Regenerate missing" button that calls the library admin endpoint, pops a confirmation dialog, and auto-refreshes the coverage stats so the user can watch the missing count tick down. The card hides itself for non-video library types.
- **Media details page (admin menu)** — "Regenerate thumbnails" and "Lock/Unlock thumbnails" appear in the dropdown next to "Analyze media" for Movie and Episode items.

## SignalR

`IClientNotifier.NotifyVideoThumbnailsReadyAsync(Guid mediaItemId)` → SignalR event `VideoThumbnailsReady` carrying the media item id. Fired at the end of `VideoThumbnailManager.RunSingleAsync` after the DB row is updated.

## What's intentionally out of scope

- **DVR recordings** — they're finished MP4-ish files but don't sit in a `MediaLibrary` with the checkbox. Adding them later would require a separate server-level toggle.
- **Per-library overrides** for interval/dimensions — settings are server-wide for now. Add `MediaLibrary` columns if denser intervals on movies vs. home videos become useful.
- **On-ingestion auto-queue** — the original spec said background-only. Hook into `MediaIngestionService` later if "new uploads should have thumbnails within minutes" becomes a requirement.
