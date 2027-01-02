# Other Videos libraries

An Other Videos library (`LibraryType.HomeVideo`) holds any video that isn't a movie or a show: family recordings, clips, lessons, concerts. It was called Home Videos until January 2027. Only the name people see changed: the code, the database and the API still say `HomeVideo`, so libraries, backups, webhooks and apps from before keep working. `LIBRARY_TYPE_LABELS` holds the name on the web, and each app has its own copy.

Every file is its own video, named after the file and dated from it, unless it is [the same video in another resolution](#the-same-video-in-another-resolution), and nothing about it is looked up online. Until this was added, Other Videos libraries could be created but no scan path handled them, so they stayed empty.

## What a scan adds

`VoraLocalMediaScannerProvider.ScanHomeVideoLibraryAsync` lists the library's new files, leaving out excluded files and files already in the library. Each one goes through `IngestHomeVideoFileAsync`:

- **One video per file.** `IMediaIngestionService.AddHomeVideoAsync` always creates a new `Movie` row in the library. A name alone never matches, so ten `IMG_0001.MOV` files from ten phones are ten videos. A video in another resolution is joined afterwards, see below.
- **Title** is the file name without its extension (`HomeVideoNames.Title`). It is never cleaned up: the name somebody gave the file is the name shown. Only a video with several versions loses the resolution from its title (`Beach Day 4K` → `Beach Day`), and not when somebody gave or locked another title.
- **Date** (`HomeVideoNames.Date`) is the first whole date in the name, stored as `ReleaseDate`. Recognised forms are `2019-07-04`, `2019.07.04`, `2019_07_04`, `2019 07 04` and `20190704`, which covers `IMG_20190704_123456`, `VID-20190704-WA0001`, `PXL_…` and similar. The separator must be the same on both sides, and the date must exist, so `20190231` doesn't count. With no date in the name, it is the file's last-modified date (UTC); with neither, there is no date.
- **Resolution** comes from a `1080p` / `4k` / … tag in the name, as for films.

## The same video in another resolution

Somebody who upscales old tapes, or keeps a small copy for travelling, has each video twice. `HomeVideoVersionManager.MergeVersionsAsync` makes those one video with several versions, as a film has. `HomeVideoVersions` decides, from the files alone:

- **The names say so.** The file name and the folders are the same once the resolution is taken out of them, and the resolutions named differ (or only one file names one). That covers `4K/Trips/Beach Day` with `1080p/Trips/Beach Day`, `Trips 4K/…` with `Trips/…`, and `Beach Day [2160p]` beside `Beach Day 1080p`. Recognised: `2160p`/`1080i`/… (with a frame rate, `4K60`), `4K`, `8K`, `UHD`, `QHD`, `FHD`, `Full HD`, `HD`, `SD`, `1920x1080`, in brackets or not, and a folder called just `1080`. A bare number in a file name is not one: `IMG_1080` is a camera's count.
- **Or the place does.** The same file in the same subfolder of two of the library's folders, whatever those are called, when the pictures differ in size.
- **And they last as long.** Within a hundredth of the length, at least a quarter of a second and at most one second. A length nobody could read never matches.
- **A name a camera gave** (`IMG_0001`, `VID_…`, `clip 3`; no word of its own) is weak evidence. It needs the resolution in the names *and* a different picture size, and never matches by place.

Two files of the same resolution (`Beach Day.mov` and `Beach Day.mp4`) stay two videos.

**When.** At the end of a library scan, which also joins videos that were there before, and after the folder watcher's analysis of a new file. Lengths come from analysis; a file not analyzed yet is probed, and only when another has a matching name. A video being watched waits for the next scan.

**What is kept.** The video added first stays, with its id. `HomeVideoVersionRepository.MergeAsync` moves everything else to it in one transaction: files, extras, watch state (watched on either is watched), ratings, collections, playlists, watchlists, watch history, remembered version and track choices, uploaded and chosen artwork, locked details, hand-edited markers, and the people tagged in it ([`video-people.md`](video-people.md)). It takes the earlier of the two dates, because the copy made later carries the later file date. No file on disk is touched.

**When it guessed wrong**, an admin picks **Manage movie → Split into separate videos…** in the video's menu (`POST /api/media/{id}/versions/split`). The sharpest file stays with the video and its history; each other file becomes a new one with the same people tagged. All of them get the `Versions` lock in `LockedFields`, which scans respect, an edit can't drop and a backup carries. **Combine versions again…** (`DELETE` on the same address) takes the lock off this video and those named like it, and merges what matches. There is no way to join two videos whose names don't match; rename the files so they do.

## Formats

`MediaFileExtensions.HomeVideo` is the video list plus the camera and phone formats: `.mov`, `.mts`, `.m2ts`, `.3gp`, `.mpg`, `.mpeg`, `.wmv`, `.webm`. Only Other Videos libraries use it, through the scanner and `FolderWatcherService.ExtensionsFor`. Movie and TV libraries keep the narrower list, so a Blu-ray folder's `.m2ts` streams are not ingested as films. `IsMedia` includes the wider list so the watcher still sees deletions. Playback needs nothing extra: a container the client doesn't list is remuxed or transcoded as usual.

## How it is reached

- **Scan Library.** `LibraryManager.DiscoverScanUnitsAsync` returns no units for an Other Videos library, so the workflow takes the whole-library path: `TriggerLibraryFolderAndFileScanAsync` → `ScanHomeVideoLibraryAsync`, then enrichment and the usual post-scan passes (analysis, scrub-bar thumbnails, overlays).
- **Folder watcher.** A new file is queued with `QueueScanNewFile` → `TriggerFileScanAsync` → `ScanHomeVideoFileAsync`. That returns a `ScanFileResult`, so the per-item post-processing runs as for a film. Deletions go through `QueueRemoveOrphanedMedia` like any video.

## Nothing is looked up online

`LibraryCapabilities.LooksUpMetadataOnline` is false for this type. `MetadataFetchService.StaysLocal` then applies, whatever provider ids the library row holds (an API-created library defaults to `tmdb_metadata`, and an empty artwork id falls back to TMDB artwork):

- **Text metadata** comes from the local provider only, so an NFO beside the file still applies.
- **Artwork** is only what sits beside the file (`FindLocalArtworkAsync`). `FetchProviderArtworkAsync` is skipped.
- **Ratings** are never fetched.

Without this, enrichment would search TMDB for a film called "Beach Day".

**Nothing is sent to the AI connection** either: no vectors, no For You prompt, no theme or story-order request (`docs/ai-connection.md`, What is never sent). For You's AI rows and "Because you watched" therefore never suggest these videos; the rows that only read the library still can.

## Posters from the video itself

When nothing sits beside a video, `MetadataFetchService.FindLocalArtworkAsync` asks `VideoFrameArtworkService` for a poster and a backdrop, whichever is missing. The result goes into the artwork list like any other source (`ProviderId` `video_frame`), so `ApplyArtworkAsync` sets it, the artwork picker lists it, and a locked or uploaded poster still wins. Every path that refreshes artwork reaches it: library enrichment, the folder watcher's new file, and a manual refresh.

- **Which frame.** The service takes one third of the way in, then halfway, then two thirds. It keeps the first frame whose mean luminance (`MeanLuminance`, on a 16×16 copy) is at least 0.08, so a fade-in or a lens cap is passed over; if every frame is dark, it keeps the brightest. The duration comes from analysis when known, else from `ffprobe`. A clip of a second or less, or one whose length can't be read, uses its first frame. Frames come from the existing `IVideoThumbnailGeneratorService.ExtractFrameAsync` (the episode-still grabber), so no GPU flags are involved.
- **Shapes.** `Compose` draws the whole frame, fitted and centred, over a blurred and darkened copy of itself that fills the canvas. The poster is 720×1080 (2:3) and the backdrop 1920×1080, so a landscape video and a portrait phone video both show the whole picture. The blur runs on a one-eighth copy that is then scaled up, which keeps it cheap at backdrop size.
- **Kept, not redone.** The files are `media_{itemId}_{partId}_frame_poster.jpg` and `…_frame_backdrop.jpg` under `StoragePaths:CustomArtwork`, served from `/api/artwork/custom/`. Once they exist, a later refresh reuses them without running ffmpeg. They are written to a temp name and then moved into place. Files no row points to any more are cleared by **Remove Unused Files**.
- **A file that won't give a frame** gets no artwork and a logged warning. The next refresh tries again.

## No intro or credits markers

`LibraryCapabilities.DetectsMarkers` is true only for Movie and TV:

- Creating or saving an Other Videos library stores intro, credits and preview detection as off.
- The analyzer reads the library type along with the toggles (`MarkerDetectionGateDto.DetectsIntro` / `DetectsCredits`, and the library-level check in `TriggerLibrarySilenceDetectionAsync`). So a library saved before this change, with the server's defaults switched on, still finds no markers on a scan. Otherwise the credits detector would mark the dark end of a video as credits, and auto-skip would cut it.

An admin's forced **Analyze** on one item still runs, as it does for any library with the toggles off. Scrub-bar thumbnails stay available (`HasVideoContent`).

## In the client

`LibraryPage` opens an Other Videos library sorted by **Date, newest first**, unless the profile has a library sort of its own or the viewer picked one for that library (see "Library sort" in `docs/frontend-client-ui.md`). The sort menu calls `releaseDate` "Date" there instead of "Release Date". Cards are the usual `MediaCard`, showing the frame poster above. Every video has its card, also when two share a name and year; other libraries list such titles once (`MediaManager.GetLibraryContentAsync`).

## Tests

| What | Where |
| --- | --- |
| Names, dates, file dates, one video per file, formats, exclusions, watcher single file | `tests/Vora.Application.Tests/Scanner/HomeVideoScanTests.cs` |
| No TMDB text, artwork or ratings; frame artwork only when nothing sits beside the file | `tests/Vora.Application.Tests/Metadata/HomeVideoMetadataTests.cs` |
| Frame choice, poster and backdrop shapes, portrait videos, reuse | `tests/Vora.Application.Tests/Metadata/VideoFrameArtworkServiceTests.cs` |
| Marker gate by library type | `MediaAnalyzerManagerDetectionTests.A_scan_looks_for_markers_only_in_libraries_that_have_them` |
| Detection toggles saved off | `LibraryManagerTests.A_home_video_library_never_looks_for_intros_or_credits` |
| Which names, places and lengths are the same video | `tests/Vora.Application.Tests/Scanner/HomeVideoVersionsTests.cs` |
| Merging, splitting and combining again | `tests/Vora.Application.Tests/Media/HomeVideoVersionManagerTests.cs` |
| What a merge and a split keep | `tests/Vora.Infrastructure.Tests/Postgres/PostgresHomeVideoVersionTests.cs` |
| `AddHomeVideoAsync` never matches | `MediaIngestionServiceTests.A_home_video_is_always_a_new_video_dated_as_given` |
| Watcher formats by library type | `FolderWatcherReconciliationTests.A_home_video_library_takes_camera_formats_a_movie_library_leaves_alone` |
| Videos that share a name are all listed | `tests/Vora.Application.Tests/Media/LibraryContentTests.cs` |
| Default sort | `src/Vora.Web/src/pages/Client/LibraryPage.test.tsx` |
