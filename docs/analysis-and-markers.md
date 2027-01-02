# Media analysis & playback markers

This doc covers how Vora locates intros, end credits, mid- and post-credits scenes ("stingers"), and (for TV) recaps and "next time on" previews, plus how those markers reach the player.

## Data model

`MediaItemAnalysis` holds **only** the file's measured `Duration` (a TimeSpan). Duration has two writers: ffprobe of the primary file (unless the `Duration` lock is set on the item), and the metadata runtime, **only while none of the item's files has a measured length** (`MeasuredLength.IsKnown`, in `MetadataMappingService`). A file holding several episodes gets the sum of their runtimes (`EpisodeRangeMetadata`). The silence-detection pass does **not** touch Duration.

A refresh used to write the runtime over the measured length every time, so a two-episode file read as one episode long and a film as its listed runtime rather than its cut. At every start `RestoreMeasuredLengthsAsync` gives any item whose length matches none of its files' measured lengths the longest of them; items with the `Duration` lock are left alone, and an item with no measured file keeps its runtime.

All marker positions live in `MediaItemMarker`:

```
Id (Guid), MediaItemId (Guid, FK + cascade), Type (enum string), Start (TimeSpan), End (TimeSpan), Order (int)
```

`MarkerType` is `Intro | Recap | Preview | Credits | CreditsScene`. `Order` is `0` for everything except `CreditsScene`, where it's `1, 2, ...` in time order. A composite index sits on `(MediaItemId, Type, Order)`.

## Detection pipeline

Which of this runs for a library is its **Marker source**: this server only, online first (the default for a new movie or TV library), or online only. Online markers from TheIntroDB and the way they merge with detected ones are in `docs/online-markers.md`.

`MediaAnalyzerManager.TriggerMediaItemSilenceDetectionAsync` runs the pipeline. Trigger sources: schedule (`DetectionTrigger.OnSchedule` / `OnAdditionAndSchedule`), media-add hook, or an admin "Analyze media" click on the per-item page (always force-runs regardless of the trigger setting).

Only Movie and TV libraries look for markers (`LibraryCapabilities.DetectsMarkers`). An Other Videos library's intro/credits toggles are saved off and read as off, so the dark end of a family video is never marked as credits and skipped. See `docs/home-video-libraries.md`.

Each Movie or TV library has its own **Enable intro detection** and **Enable credits detection** switches (Manage and Create library). For a movie, intro detection covers the studio logos and opening titles at the start (the first joint silence and black gap in the first 8 minutes, or a named opening-title chapter); switch it off and a movie gets no Intro marker, so the player offers no Skip Intro. The flag decides what each run looks for, on a scheduled, new-item and forced (Re-analyze all, per-item Analyze) run alike: with intro off and credits on, a forced run still looks for credits only, and when both are off a forced per-item Analyze looks for everything. Turning a switch off does not delete markers already stored; they go the next time the item is re-analyzed (**Re-analyze all** on the library, or Analyze on the item), as with the credits switch. **Delete markers** on the Marker coverage card (`POST /api/libraries/{id}/markers/remove` → `QueueRemoveLibraryMarkers`) removes them at once: it cancels the library's **Analyze Library** task, then on the same `LibraryMaintenanceKey` deletes the markers of every movie and episode in the library whose markers aren't locked and clears their `MarkersAnalyzedAt` (`IMediaRepository.RemoveLibraryMarkersAsync`, 1,000 items per transaction), so **Analyze library** finds them again while detection is on. Hand-edited (locked) markers are kept, and the audio fingerprints stay as a cache. It sends `LibraryUpdated` when done, which the coverage card reloads on.

Detection runs as a **tiered fallback**: the cheapest authoritative source wins, and only when it can't produce the wanted markers does the pipeline fall through to the next tier.

- **Tier 1 — embedded chapters** (`FFmpegAnalyzerService.ReadChaptersAsync` → `ChapterMarkerMapper`). A metadata-only `ffprobe -show_chapters` (no decode). When a release ships named intro/credits chapters ("Opening Titles", "End Credits", "Previously On", "Next Episode Preview") they're mapped to markers by title keyword and used as-is, skipping the FFmpeg decode entirely. Chapters are only trusted when they cover **every** enabled marker type (`ChapterMarkerResult.Covers`); a partial cover, unnamed scene chapters ("Chapter 1"…), or no chapters falls through to Tier 3. Intro/recap chapters must sit in the first 8 min and credits/preview chapters in the last 60% — an out-of-place title is ignored. "Opening credits" classifies as intro (not the credits roll); "next episode preview" as preview; "Mid-Credits Scene", "Post-Credits", "Stinger" as a `CreditsScene` (several are kept, ordered by time, and `MarkerMerge` prefers them over detected scenes). A movie with a TMDB stinger flag is only covered when its chapters also name the scene (`Covers(…, expectsCreditsScenes)`); otherwise the tail is decoded to find it. Every chapter start, named or not, is also handed to the assembler as a boundary (`ChapterStarts`) — disc authors nearly always put one where the end credits begin.
- **Tier 2 — audio fingerprinting** (`MediaAnalyzerManager.ComputeSeasonFingerprintIntrosAsync` → `AudioIntroDetector`, **intros only**, Jellyfin Intro-Skipper style). Runs once per season before the per-episode fan-out: each episode's head window (first 10 min) is fingerprinted with Chromaprint (`fpcalc`, via `FFmpegAnalyzerService.ExtractAudioFingerprintAsync`), fingerprints are cached in `MediaItemAudioFingerprint` (keyed by a file-size identity, so re-runs skip extraction), then `AudioFingerprintComparer` cross-correlates every episode against its siblings and `AudioIntroDetector` keeps an intro only where a **quorum** of siblings agree on its location. Needs ≥ 3 episodes; failures fall back silently. This catches intros silence/black can't — music over the theme, non-black title cards. Credits are **not** fingerprinted (outros vary too much); they stay on Tier 3. Per-episode, `MarkerMerge` applies precedence **chapters > fingerprint (intro) > silence/black**. On a **non-forced** run `RunSeasonSilenceDetectionAsync` first calls `IMediaRepository.SeasonHasPendingMarkerWorkAsync`; when every episode is already analyzed (or marker-locked) it skips this whole audio-fingerprint decode plus the per-episode fan-out — both would only be discarded — and jumps straight to `FinalizeSeasonMarkersAsync`. So re-running "Analyze library" over an already-analyzed library costs a cheap per-season query instead of re-decoding every season's audio. A forced run (Re-analyze all) bypasses the gate, unless it is resuming after a restart: then it carries `analyzedBefore` (when it was asked for) and the gate asks whether any episode was analyzed before that (`docs/task-resume.md`).
- **Tier 3 — silence/black detection** (the pass below). The universal fallback. When a fingerprint intro was found for an episode, the silence/black **head** decode is skipped (`SilenceDetectionParameters.SkipHeadWindow`) — that's the fingerprint tier's performance win: the head video decode is replaced by the cheaper audio fingerprint. Only the tail (credits/preview) is decoded, unless the episode's subtitles hold a recap line (below): then only the stretch before the fingerprint intro starts is decoded too (`HeadWindowEndSeconds` = the intro's start), to find where the recap ends. When the credits are already known (a hand edit or an online marker), the tail is skipped too (`SkipTailWindow`): the assembler reads nothing from it without credits detection.

The silence/black tier per file is:

1. **Noise-floor probe** (`FFmpegAnalyzerService.ProbeMeanVolumeDbAsync`) — runs `ffmpeg -af volumedetect -vn -sn` and parses `mean_volume` from stderr.
2. **Dynamic silence threshold** — `threshold = mean_volume + SilenceThresholdOffsetDb` (default offset −12 dB; admin-tunable). If the probe fails it falls back to a fixed −40 dB.
3. **Joint silence + black-frame pass** (`AnalyzeSilenceDetectionsAsync`) — one ffmpeg invocation with both `silencedetect=noise={threshold}dB:d={minSilence}` and `blackdetect=d={minBlack}:pix_th=0.10`. stderr is parsed into two parallel interval lists. The tail pass also samples the picture, for movies and episodes alike: after `blackdetect` the chain adds `fps=1,scale=-2:240,format=yuv420p,signalstats` with one keyed `metadata=mode=print` per stat (an unkeyed print would echo blackdetect's own frame tags), giving one `PictureSample` a second — `SATAVG` (colour), `YLOW`/`YAVG`/`YMAX` (10th-percentile, mean and peak brightness). It rides on frames the black detection already decodes: on an 11-minute 1080p credits window the pass took ~11 s with or without it. Cover-image streams are discarded on input (`CoverImageStreams`, see `docs/video-thumbnails.md` → Cover images), so `blackdetect` reads the film and not an embedded poster.
4. **Marker assembly** (`MarkerAssembler`) — see below.
5. **Atomic replace** (`MediaRepository.ReplaceMarkersAsync`) — old markers for the item are deleted and the new set inserted in one transaction.
6. **SignalR push** (`MediaAnalysisUpdated`) — clients on the affected page (player, details page) refresh.

**When markers are redone**: only for a title whose `MarkersAnalyzedAt` is empty. The file probe (`RunFileAnalysisAsync`) empties it for a new file, and for a file that changed on disk only when it plays differently: a re-probe whose duration is within 0.1 s of the last one and whose picture size is the same (`PartTimeline.Unchanged`) keeps the markers and the preview thumbnails. A tag edit (Tdarr, mkvpropedit and the like) grows a file by a few hundred bytes without moving anything, and Radarr and Sonarr set its date back afterwards, so only the size shows it; treating that as a replaced file once sent a whole 4K library (4,454 files) back through detection and thumbnails in one night.

For a TV show or season, every episode runs the per-file pipeline, then a **season post-pass** clusters intro-end and credits-start timestamps across the season and snaps in-cluster episodes to the median.

## Marker assembly (movies)

Inputs: the silence intervals, the black-frame intervals, the file's `Duration`, and the TMDB `HasMidCreditsStinger` / `HasPostCreditsStinger` flags (already populated by `TmdbMetadataProvider` from keywords 179431 / 179430). The flags choose among the scenes the picture analysis finds (mid keeps the first, post the last), and when the cuts find fewer scenes than the flags list, they start a second look for lit picture inside the crawl (**CreditsScene**, below); with no flag, no scene is kept. A refresh that changes either flag clears the movie's `MarkersAnalyzedAt` and `LastOverlayGeneratedAt` (`MetadataMappingService.ApplyCoreMetadata`), so the next analysis run looks at it again and its stinger badge is redrawn; before that, a flag that arrived after analysis was never acted on.

The algorithm joins silence and black intervals: a "joint gap" is a stretch where audio is below threshold **and** the frame is black. A joint gap is a stronger scene-boundary signal than either alone — it filters out a music-under-credits roll (audio not silent) and dim shots (audio silent but not black).

Markers emitted:

- **Intro** — `[0, jointGap.End]` for the first joint gap inside the first 8 minutes.
Movies first look for the **credits crawl** in the picture samples (`FindCreditsCrawl`). A sample is crawl when it is grey text on black: colour ≤ 1.5, 10th-percentile brightness ≤ 24, mean ≤ 50, peak ≥ 140 (peak < 40 is black). The thresholds hold for SDR and PQ HDR alike (HDR crawl text peaks ~160, SDR ~180–230). The crawl starts at the first crawl sample in the last 20% of the runtime that opens a 30 s window of ≥ 75% crawl (≥ 10 samples) **and** after which ≤ 40% of the file is picture — a dark grey scene followed by more movie fails the second test. If more than 20% of the movie before the credits already reads as crawl (black-and-white or heavily desaturated films — Logan, The Batman's dark scenes), the samples are ignored. A crawl that begins on a black run starts at that black.

- **Credits** — from the start of the title sequence before the crawl: the earliest chapter start, or black run ≥ 2 s, within 135 s before the crawl; otherwise the crawl itself. Brief (~1 s) fades are cuts inside the last scene, so they don't count. When no crawl is found (coloured credits, a crawl over photos, a desaturated film) it falls back to black frames: the first merged black region ≥ 60% of `Duration` that leaves ≤ 20% behind it. Measured on QA files, the fallback alone started the credits 2½–30 minutes into the movie on Ant-Man, Deadpool, Jurassic World, Oppenheimer and Batman v Superman; with the crawl all five land on the cut to the credits. Known gaps: a title sequence that opens without a fade (Ant-Man) starts the credits at the next long fade — there the start of the mid-credits scene, which then goes unmarked — and The Batman's red credits still fall back and start 30 minutes early.
- **CreditsScene** — with a crawl, the credits are cut at black runs and chapter starts; a segment is a scene when ≥ 65% of its samples are picture (neither crawl nor black). The first segment is the title sequence and never a scene, a candidate must end no earlier than the crawl (so title cards split by a fade aren't scenes), and scene segments after the crawl begins that are ≤ 8 s apart join into one (a fade inside a post-credits scene). Without a crawl, candidates are the stretches between joint gaps. Either way a candidate is 8 s – 5 min and at most half the credits — the crawl over music used to become one 7–20 minute "scene" (52 of QA's 127). TMDB's flags pick among the candidates: a **mid-credits** scene is the **first**, a **post-credits** scene the **last**, both give first and last; no flags, no scenes. **When a crawl was found but the cuts give fewer candidates than the flags list** (a scene cut straight into the crawl and back, a post-credits scene with no fade before it), the per-second samples from the crawl's start are read again (`WithLitScenesInTheCrawl`): a stretch of lit picture (picture with mean > 50 or 10th percentile > 24, so coloured logos and credit cards on black don't count), gaps of ≤ 3 s of anything else inside it, ended by more crawl, a longer dark stretch or the end of the file, under the same 65% and 8 s – 5 min – half-the-credits limits, and not overlapping a scene the cuts found. It never looks before the crawl, and never moves the Credits start: a scene between a picture title sequence and the crawl (Pitch Perfect 2: two minutes of marked-up cast photos, then a two-minute scene, then the crawl) looks like the movie itself in these samples, and a guess there would make Skip Credits skip the end of a film. When a flagged movie still gets no scene, the analyzer logs what it saw from 8 minutes before the credits (`MarkerAssembler.DescribeTail`: picture, dark, crawl and black runs, black frames, chapter starts), for tuning from a real file. Markers assembled before these rules stay until the library is re-analyzed with **Re-analyze all** on its marker coverage card; nothing re-runs them automatically.

## Marker assembly (TV)

Same Intro logic, plus:

- **Credits** — no crawl detector (that is for movies). The credits start at the first merged black region ≥ 60% of `Duration` that leaves ≤ 4 minutes behind it **and** opens on credits: at least half of the picture samples in the 30 s from its start are black, crawl or near black (mean ≤ 25, which takes in Better Call Saul's white text on black, a little over the crawl's colour limit; `OpensOnCredits`). A fade that comes back to picture is an act break, and so is a fade into a dark scene (B99's dark scenes have a mean of 33–45). A region leaving less than 5 s is the episode's last black frames. When nothing fits, the episode gets no Credits marker; Up Next still comes up over the last 15 s. On QA's Brooklyn Nine-Nine (credits over the last scene, then three logo cards and 2 s of black) the old rule, without the picture test, took the fade into the last act as the credits in 17 of the 35 episodes measured (seasons 1, 2 and 8), 2–4 minutes before the end; it now gives none, as it does for Community, whose tag scene runs under the credits. Breaking Bad, Better Call Saul and Chernobyl, whose credits run on black, keep the fade into them. Episodes analyzed before this keep their markers until **Re-analyze all**.
- **Recap** — a named recap chapter wins (Tier 1). Otherwise, first from the subtitles, as Jellyfin's Intro Skipper does: `RecapCues.PickTrack` takes a full text track of the episode's own file (English first, never forced or image), `IMediaAnalyzerService.ReadSubtitleCuesAsync` reads its first 2 minutes or up to a fingerprint intro's start (`ffmpeg -map 0:N -t … -f webvtt`, or the sidecar file), and the first line matching `RecapCues.IsRecapLine` ("previously on" anywhere; "was bisher geschah", "anteriormente en", "précédemment dans", … opening the line; markup and speaker labels removed) is `RecapCueStart`. The recap starts at 0 when that line is in the first 5 s, else at the end of a black in the 10 s before it (a cold open first), and ends at the first black ≥ 2 s that starts ≥ 15 s into it, or else the first chapter start, no later than 120 s after the line and before the intro (its start when fingerprinted, its end when found from silence/black). Nothing that could end it means no recap, never a guess. Without a recap line: if there's a joint gap **before** a silence/black intro inside the first 90 seconds, that gap's end becomes the recap end (`[0, gap.End]`); a fingerprinted episode without a line gets no recap, since a cold open would look the same.
- **Preview** — first scene-like stretch (≥ 8 s, > 3 s past credits start) inside the credits region. Falls back to the trailing post-credits tail if no embedded scene is found.

The state machine treats `Preview` exactly like `CreditsScene`: a "Skip to Preview" button when one is upcoming.

## Season post-pass

After every episode in a season is processed, `FinalizeSeasonMarkersAsync` clusters per-episode markers. Settings:

- `EpisodeIntroClusterToleranceSec` (default 5) — ± window for "same time"
- `EpisodeIntroClusterMinAgreementPct` (default 70) — minimum % of episodes that must agree before clustering wins

For each of `Intro.End` and `Credits.Start`: take the median timestamp across the season; if ≥ N % of episodes are within tolerance of the median, the median wins. Each episode's marker is snapped to the median **only if** that episode is itself in the cluster. Outliers (recap-heavy openers, finales with extended credits) keep their individually-detected values.

The post-pass runs as an in-memory pass plus at most N small writes per season — cheap compared to the per-episode ffmpeg passes.

## Manual edits & locks

Admins can edit markers by hand from the per-item ⋯ menu → "Edit markers" (`MarkerEditorModal`). The modal loads the current markers + lock state, lets you add/edit/delete markers, change types, set start/end as HH:MM:SS, and assign `Order` to `CreditsScene` markers. Saves go through `PUT /api/media/{id}/markers`, which atomically replaces the marker set via `ReplaceMarkersAsync` and fires `MediaAnalysisUpdated` so any open page refreshes live.

The lock mechanism reuses the existing `LockableEntity.LockedFields` list: when `"Markers"` is present, automatic re-analysis skips that item. Specifically `MediaAnalyzerManager.RunMediaItemSilenceDetectionAsync` and `FinalizeSeasonMarkersAsync` both check `AreMarkersLockedAsync` early and bail out, so neither per-item detection nor the season cluster snap can overwrite manual edits. Toggle the lock from the editor — `PUT /api/media/{id}/markers/lock`. Admin "Analyze media" clicks still force-run, but they respect the lock too; admins must unlock first if they really want to re-detect a locked item.

A marker saved from the editor is `Manual` (`MediaItemMarker.Origin`) unless it matches what was there to half a second. Detection keeps `Manual` markers on an unlocked title too, in every library, and decodes only for the kinds they leave open (`OnlineMarkerMerge.KeptFromDetection`), so correcting one intro no longer needs the lock to survive a Re-analyze.

## Player UX

The player loads markers when `currentMedia.id` changes (from `PlayableMedia.skipMarkers` if pre-loaded, otherwise via `GET /api/media/{id}/markers`). It listens to `MediaAnalysisUpdated` and refetches when the current item is the target.

The contextual skip prompt is derived from `(currentTime, markers, playbackPrefs)`:

| Current position | Button | Action |
| --- | --- | --- |
| Inside `Intro` | Skip Intro | seek to `Intro.End` |
| Inside `Recap` | Skip Recap | seek to `Recap.End` |
| Inside `CreditsScene` or `Preview` | *(none — let the user watch)* | — |
| Inside `Credits` with an upcoming scene ≥ `MinimumCreditsSceneSeconds` away | Skip to Scene / Skip to Preview | seek to that scene's `Start` |
| Inside `Credits` with no upcoming scene | Skip Credits | seek to near the end (`duration − 2`) |

The button (and **Skip commercial**) shows for 10 seconds when a prompt appears, then only while the player controls are up, as on Android and Roku. A prompt is new per kind and target (`skipPromptKey` in `components/Player/playerPromptTiming.ts`; Skip Credits is one prompt however its target moves), and `useMsSinceShown` times it. A commercial's button no longer goes away for good after 20 seconds. In the Vora Desktop player the chip still shows for as long as the marker lasts.

On the web the button sits at the right edge of the controls (the same `max-w-screen-2xl` column and padding), 8rem up while the controls are hidden and 1rem above them while they are shown: `GlobalVideoPlayer` measures the bottom controls with `useElementHeight` and `skipPromptBottom` turns that into its `bottom`, so it never covers the seek bar however the controls wrap. On the web the button takes focus when it appears, so one Enter or remote OK skips (`useSkipPromptFocus`, `SkipPromptButton`). Each prompt takes it once, also with the controls hidden, and not while a panel or dialog of the player is open. Moved off by the viewer, it is not taken back until the next prompt. When the prompt goes with focus on it, focus returns to the player control that had it, else to the player itself (`tabIndex={-1}`), never to the page. Space stays play and pause on it (`data-player-space`) and does not press it too; the arrows still seek and change the volume. It focuses as a fill, never a ring, and the browser's `:focus-visible` rule keeps a mouse viewer from seeing focus at all.

**Autoplay:** when an episode or a playlist item finishes, Up Next starts the next one (`UserProfile.AutoPlayNext`, on by default, beside the auto-skip flags in Settings → Account). The Up next card appears over the last 15 seconds and counts down ("Playing in 12s") with Cancel. The count is the larger of the time left in the item and the rest of 10 seconds since the card appeared, and the next item starts only once this one has finished **and** the card has been up for 10 seconds (`upNextCountdownSeconds`, `upNextStartsNow`, used by `useUpNextAutoPlay` on the web and the desktop). So Skip Credits, which leaves 2 seconds, still counts down from 10. A film with no next item just shows its related rows. The next item's artwork is drawn the size of the Currently playing video beside it (a 16:9 still at `w-96`, a poster at that height, `w-36`), a `MediaCard` with its play badge that is the one thing to click or focus, ringed like every tile; its show, season and episode, title and overview sit to its right with no card around them, and below it on a phone. "Finished" is `usePlaybackFinished`, not only the `ended` event (`docs/streaming.md`).

**Back to full screen:** until the item has finished, the Currently playing video is a tile too. Focus starts on the next item's artwork; Left reaches the video (the overlay's plain arrows move focus through `useSpatialNavigation`, and Shift with an arrow still seeks), Right goes back, and it rings like an artwork tile. A click, Enter or OK on it (`dismissUpNext` in `usePlaybackController`) puts the same `<video>` back to full screen with no seek and no new session, and Up next and its countdown stay away for the rest of the item, wherever the viewer seeks. When it finishes Up next comes back as at any finish, counting down from then; the next item starts over. Once finished the video is not a button (`canDismissUpNext`). Its corners belong to a wrapper (`overflow-hidden`, the tiles' `--vora-radius-md` and a `clip-path` of that radius), never to the `<video>`: the radius used to sit on the video (`rounded-xl`, twice the tiles'), grew from square during the shrink (`transition-all`), and a browser may draw a playing or HDR video as a hardware overlay that ignores a radius on the element. Vora Desktop never shrinks the video: its card's **Keep watching** (`dismiss-up-next`, offered while `upNext.dismissible`) does the same.

Auto-skip honors per-profile flags `AutoSkipIntro` / `AutoSkipCredits`. **`Skip to Scene` is never auto-skipped** — that would silently bypass the thing the user wanted to see.

The seekbar paints marker bands inline: dim white for Intro/Recap, blue for the Credits roll, accent color for `CreditsScene` / `Preview`. Bands render under the progress fill so they show only on the unwatched portion.

## Settings reference

Per-profile (`UserProfile`):

- `AutoSkipIntro` / `AutoSkipCredits` (bool) — automatic seek when entering those markers
- `MinimumCreditsSceneSeconds` (int) — hide "Skip to Scene" when the next scene is within N seconds

Server-wide (`ServerSetting`):

- `SilenceThresholdOffsetDb` (int, default −12) — offset below mean volume that counts as silence
- `SilenceMinDurationMovieSec` / `SilenceMinDurationEpisodeSec` (double, defaults 1.5 / 1.0)
- `BlackFrameMinDurationSec` (double, default 0.5)
- `EpisodeIntroClusterToleranceSec` (int, default 5)
- `EpisodeIntroClusterMinAgreementPct` (int, default 70)
- `AnalyzeConcurrency` (int, default 2, clamped 1–16) — how many items an Analyze run decodes at once
- `AnalyzeUseHardwareDecode` (bool, default `true`) — whether the FFmpeg silence/black passes decode on the GPU. Gated by the global `UseHardwareAcceleration`, so the pass decodes on the resolved GPU (CUDA on NVIDIA, VAAPI on Intel and AMD; see `docs/hardware-acceleration.md`) only when **both** are on. Turn it off to keep analysis on the CPU and leave the GPU for playback transcoding or other apps (e.g. Tdarr).

All eight server fields are editable from Admin → Settings → Detection Tuning (the Analysis tab).

## API surface

Read (any authenticated user):

- `GET /api/media/{id}/markers` → `MediaMarkerVM[]` — player fetch
- `MediaDetailsVM.Markers` — included in the regular details fetch so the details page has markers without a second round-trip
- `GET / PUT /api/users/profiles/me/playback-preferences` → `PlaybackPreferencesVM` — per-profile auto-skip flags, `AutoPlayNext`, `UpNextOrder` (`InOrder` / `WhereILeftOff`) and `EpisodeLayout` (`Row` / `List`), the last three nullable on PUT: an app that leaves one out keeps the profile's value (`docs/frontend-client-ui.md`)

Admin-only:

- `PUT /api/media/{id}/markers` — atomically replace the marker set for an item
- `GET / PUT /api/media/{id}/markers/lock` → `MarkersLockDto` — read or toggle the "Markers" lock
- `POST /api/media/{id}/analyze` — force-run detection on one item (respects the lock)
- `POST /api/libraries/{id}/analyze` — queue detection for every playable item in a library (respects the lock per item)
- `GET /api/libraries/{id}/marker-coverage` → `MarkerCoverageVM` — counts by marker type across Movies + Episodes in the library

## Admin operations

- **Admin → Settings → "Detection Tuning"** — edit the six server-wide tuning knobs.
- **Library admin page → "Analyze library"** — queue marker detection across every playable item in the library. Respects per-item locks; admin click force-runs the detection trigger gate.
- **Library admin page → "Marker coverage" card** — counts of items with each marker type, plus a "Missing duration" tile that turns red when ffprobe data is needed before assembly can run. Counts are scoped to playable items (Movies + Episodes); they don't include TvShows or Seasons. Click Refresh after a library analyze to see updated numbers — the dashboard does not auto-poll.
- **Media details page → ⋯ menu → "Analyze media"** — force-runs the per-item pipeline regardless of `RunDetections` mode. Cascades for shows and seasons. Still respects the per-item lock.
- **Media details page → ⋯ menu → "Edit markers"** — opens the manual editor modal. Use the Lock button to protect manual edits from being overwritten by future auto-detection runs.
- After analysis or manual edits complete, `MediaAnalysisUpdated` SignalR fires and any open details page or active player refreshes markers live.
