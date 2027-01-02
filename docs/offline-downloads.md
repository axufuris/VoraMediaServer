# Offline downloads

Saving titles inside Vora's phone, tablet and Windows apps (`Vora.Application/Downloads`, `/api/downloads`, `OfflineEndpoints`). A browser, a TV and a Roku save nothing. This is not [`reader-apps.md`](reader-apps.md): there a book's own file leaves Vora, here it stays inside the app, which removes it when the account loses the permission.

The server keeps no list of what a device has saved. The app sends its list and the server answers what may stay.

## Who may save

`Users.CanSaveOffline` (**off** by default, always on for an admin) and `Users.BestOfflineQuality` (`Original`, `P1080`, `P720`; video only), copied by access templates. They reach the server's checks through the profile token's `canSaveOffline` and `bestOfflineQuality` claims. `ServerSetting.OfflineDays` (Settings → Playback, 30, 0 to 365) is how long downloads open without reaching the server; 0 means no limit and is sent as no `validForSeconds`.

## The check

`POST /api/downloads/check`, up to 1,000 titles:

- `allowed` is false when the account may not save: the app removes everything. It is an answer and not a 403, so an app never has to guess from an error.
- `deviceKey` is made once per device and stored on `ClientDevice.OfflineKey`. A device that an admin removed comes back with a new row and so a new key; the app's old key no longer matches and `removeAll` tells it to start over. An app that sends no key is new and is only given one.
- Each title is `Ok`, `NotAllowed`, `Gone` (left the server; the app keeps it) or `Newer` (another `version`). `OfflineVersions` makes the version from each file's id and size.

## Preparing

`POST /api/downloads/prepare`, up to 50 titles, answers the files to save, or `Preparing`, `NotPossible` with a sentence, or `NotFound` for a title the profile can't open.

| Title | Files |
| --- | --- |
| Film, episode, home video | One file and each subtitle beside it: a version as it is, or a smaller copy (below) |
| Recording | The recording as it is |
| Audiobook, song | Each file as it is when the app named its ending in `audioFormats`, else an MP3 made by the server. Apple Lossless shares its endings with AAC, so it is only sent as it is when the app also names `alac` |
| Podcast episode | The feed's own address; the server never fetches it |
| E-book, comic | One ZIP made by the server |

Covers and backdrops are the title's artwork address, which can be on another site. Their size isn't known.

**Packages** (`OfflinePackages`, `OfflineBookPackages`) live in `offline/` under the transcode folder, named after the title and its version, made one at a time and removed after two days. A request waits up to eight seconds for one and then answers `Preparing`; the `DownloadReady` event tells the profile when it is done. An e-book's package is what `read-url` serves, cleaned the same way: `manifest.json` without the narration, `positions.json` and `content/…` under decoded names. A comic's is `pages.json` with package paths, `panels.json` and `pages/`. A book with no file to read but a PDF gets `pages.zip`: the answer of `/api/books/{id}/pages` as `pages.json`, and `pages/`.

## Smaller copies

`Downloads/Copies`: a 1080p (about 8 Mb/s) or 720p (about 4 Mb/s) copy of a film, episode or home video, made on this server.

- **When one is made** (`OfflineManager.PrepareVideoAsync`): the quality asked for, never above the account's best. A version that fits that picture, is at most half again the target's bitrate and plays on the device is sent as it is. Otherwise a copy is ordered from the smallest version that is still large enough, one without HDR first (`OfflineCopyRules`). *Original* for an account whose versions are all too large gets a copy at its best quality. When no copy can be made, the largest allowed version is sent, and with none the answer is `NotPossible` with the reason.
- **Looking without ordering:** `onlyChoices: true` on the request answers `Choices` with the sizes and starts nothing, for a screen that lets the person pick. Without it, `prepare` orders what it is asked for, at the account's best quality when *Original* is above it.
- **`choices`** lists the original when it is allowed and every smaller quality the account may have, with the real size of a file or a finished copy and an estimate for one not made yet.
- **What it is** (`CopyArguments`): MP4 with its index first, H.264 in 8 bits with HDR tone-mapped, a video stored on its side turned upright (its turn is read first when an older scan never did), stereo AAC with one track per language and no commentary. Text subtitles inside the file come as WebVTT files beside it, read while the copy is made; picture subtitles are left out.
- **Streaming comes first** (`OfflineCopyEncoder`, `OfflineCopyWorker`): one copy at a time, oldest first, started only when nothing is being converted for a viewer. One that is running pauses while something is, or stops and starts over later where FFmpeg can't pause (only jellyfin-ffmpeg can). It is never an `IEncodeSource`, so it takes no viewer's slot. A graphics card that fails leaves the copy to the processor. Transcode workers are not used: they make HLS pieces only.
- **Space**: `ServerSetting.OfflineCopyLimitGb` (Settings → Playback, 50, 0 turns copies off). A copy waits until it fits in the limit and leaves 2 GB free on the drive; collected copies are removed early to make room. They live in `StoragePaths:OfflineCopies` (`<data>/offlinecopies`), not the transcode folder, which can be in memory.
- **Removal**: an hour after everybody who asked has collected it, or seven days after it was made. Collected means a response that included the file's last byte was sent in full (`CollectedFileResult`). A copy being read is never removed.
- **`version`** is the source file's, so a copy is `Ok` in the check until that file changes, also after the server has removed it.
- `OfflineCopies` holds one row per file, quality and source version, shared by everybody who asks; `OfflineCopyRequests` who asked, each told by `DownloadReady`, also when it failed. A failed copy is tried again on a request an hour later. A copy cut short by a restart starts over.

## The file address

`GET /api/downloads/file/{token}` is anonymous, because a download can outlive the sign-in token it was asked with. The token is sealed for 24 hours in the `offline` scope and names one file of one title, never a path. It answers ranges and an `ETag`, so `Range` with `If-Range` continues a broken download, and a changed file starts over.

## Only for a profile

An account that has signed in but not chosen a profile gets a 403 with the code `profile_required` from the check, preparing and progress. Answered as usual, the check would say that nothing may be kept and progress that nothing was found, and an app would throw away its downloads and the places it still had to send.

## Allowed hours

Outside a profile's allowed hours the check and the progress still answer (`OpenOutsideHours`), so an app never takes the hours for a lost permission and removes its downloads. `openTimes` in the check lists when the profile is open in the coming days, in UTC (as long as downloads open without the server, 90 days at most; `null` for a profile without hours), so an app can hold to the hours while it has no connection. Preparing is refused, and the file addresses stop a minute after the hours end like every signed address. A smaller copy that was asked for in time is still made, and waits its seven days to be collected.

## Progress

`POST /api/downloads/progress`, up to 500 entries, taken even from an account that may no longer save, because the reading and watching happened. Times are *seconds ago*, since a device's clock can be wrong.

- Each entry has a `key` the app makes up. `OfflineEntries` (profile + key) remembers it for 180 days, so sending the same list twice counts once.
- Entries run oldest first. A place older than the server's is answered `Older` and changes nothing. `Finished` holds even when another device has a later place.
- An entry that fails stops the run. Entries after it have no result, and the app sends those again.
- `Played` writes the history of a film, episode or song at the time it happened. Books and comics make their history from places, and podcasts and recordings keep none, so `Played` for them is accepted and ignored.

## Not built

Smaller copies of recordings, and the narration inside an e-book's package.

## Tests

`Downloads/OfflineManagerTests`, `Downloads/OfflineCopyTests`, `OfflineCopyEncoderTests` (two need FFmpeg), `PostgresOfflineCopyTests`, `Downloads/OfflinePackagesTests`, `PostgresOfflineTests`, `OfflineEndpointTests`.
