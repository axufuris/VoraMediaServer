# Files changed under the same name

An upgrade often keeps the file name: Radarr or Sonarr deletes the old release and writes the new one at the same path, a symlink is pointed at another release, or a tagger rewrites a song. The scanner returns nothing for a path it already holds, so each of these needs its own way in. This doc covers how Vora notices such a file and what it reads again.

## How Vora hears about it

Four routes, most precise first. All of them end in the same re-read (below).

1. **The Arr webhook** (`docs/media-webhooks.md`). An *On File Upgrade* names the file at once. It queues `QueueScanNewFile` (or `QueueScanNewMusicFile`), which falls back to the re-read when the path is known. Lidarr's retag trigger goes the same way.
2. **The native watcher** (`NativeFolderWatcherProvider`, `FileSystemWatcher`). A delete and a create are reported as before. An overwrite in place raises `Changed` many times while the copy runs, so `Changed` on a media file only touches a `QuietPeriods` entry (`RewriteQuietPeriod`, 30 s). The path is handed on (`Rewritten`) once nothing has written to it for that long. `NotifyFilters.LastWrite` is on for this.
3. **The polling watcher** (`PollingFolderWatcherProvider`). Each sweep lists the library with `ResilientDirectory.EnumerateFileInfos`, so the size and time come from the listing with no second read per file. Each media file gets a `Signature`: a symlink's target as `->target` (a link is never followed into a FUSE or network mount here), else `length@lastWriteTicks`. `Settle` compares the sweep with the last one:
   - a new or unchanged file just becomes known;
   - a changed file is held in `Settling` and keeps its old known signature;
   - it is reported only when the next sweep sees the **same** new signature, so a file still being copied is not read while it grows;
   - an incomplete sweep (a folder that couldn't be read) keeps whatever it could not see, so a network blip forgets nothing.
4. **The changed-file check**, when a library's watcher starts and then **once an hour** (`FolderWatcherService.ChangedFileCheckInterval`), whichever watcher is picked. Polling signatures live only in memory, and a link's signature can't see its target being replaced, so this check covers restarts and links. `ChangedFileCheck.FindAsync` lists each folder that holds a part and compares the size stored on the part with the size on disk (`LinkedFiles.SizeOnDisk`, which follows links):
   - a video part counts as changed only once it has been analysed (`LastAnalyzedAt`); one never analysed is the analysis pass's job;
   - a music part counts as changed when its size differs;
   - a music part stored with a link's own length (older scans used `FileInfo.Length`, which on Linux is the link's) or with no size just gets its real size (`SetPartFileSizesAsync`), with no re-read.

   Changed files skip the library's exclude filters, then go to one `QueueRereadChangedFiles` task per library. `NotYetQueued` remembers the size each path was queued at, so a file whose re-read cannot fix its stored size (an unreadable file) is not queued every hour.

## The polling interval

**System Settings → Core → Scanning → Real-Time File Watcher → Polling Interval (seconds)**, shown when the Polling Watcher is picked: `ServerSetting.FolderWatcherPollingInterval`, 30 by default, 10 at least in the form. With settling, a replaced file is read again one to two intervals after its copy finishes. The hourly check has no setting.

## What is read again

**Video** (`TaskQueueManager.RereadKnownFileAsync`): the item that owns the file (`GetItemOwningFileAsync`) is analysed with `AnalyzeChangedFileAsync`. It re-probes only parts whose size on disk differs from the stored one (`PartNeedsAnalysis`), and returns whether any part was probed. Only then does the item get, in order:

- its subtitles pre-extracted again (`QueuePreExtractMediaItemSubtitles`);
- marker detection, when the library detects on addition (`TriggerMediaItemSilenceDetectionAsync`, `isAdditionTrigger`; the `Markers` lock still holds);
- its poster badges redrawn (`GenerateOverlaysForMediaAsync`), so a 1080p release upgraded to 4K HDR gets the 4K and HDR badges. Badges come only from the item's own parts, so its season and show are left alone.

A batch queues one addition-thumbnails pass for the library at the end, if the library wants them. A file that probes the same as before keeps its markers and thumbnails (`PartTimeline.Unchanged`, `docs/analysis-and-markers.md`).

**Music** (`VoraLocalMediaScannerProvider.RereadMusicFileAsync`, through `LibraryManager.TriggerMusicFileRereadAsync`, or the fallback in `TriggerMusicFileScanAsync`). The file's tags are read as a scan would read them (`IngestMusicFilesAsync` with the file's `KnownMusicFile`: its album, track and how many files that track has), and then:

- **same album, and the track's only file**: the track is kept, so its plays, likes, ratings and playlist places stay. `RefreshTrackFromFileAsync` applies the file's tags (`MediaIngestionService.ApplyFileTags`): the title only when nobody renamed the track (`Title` still equals `OriginalTitle`), the number, disc and artist unless locked, duration, codec, sample rate and bitrate, the file's advisory tag over a provider's, and the ISRC through `ApplyIsrc` (a new recording drops what a provider said about the old one);
- **another album, or a track shared with another file**: the file is matched like a new one (`EnsureTrackAsync`), its part moves there (`MoveMediaPartAsync`, which also stores the size on disk), and the old track is deleted if it has no files left (`RemoveTrackIfItHasNoFilesAsync`). An album left empty stays, as it does when a file is deleted (`docs/music-library-scanning.md`).

## Limits

- A replacement with exactly the same size is reported by the polling and native watchers, but `PartNeedsAnalysis` compares sizes only, so a video part is not re-probed. Two releases almost never share a byte count.
- The hourly check reads the folders of every part in a watched library. Libraries without real-time watching are only covered by the webhook and the analysis pass (`CheckLibraryFilesOnDiskAsync`, `docs/scanning-and-tasks.md`).

## Tests

`ReplacedFileDetectionTests` (signatures, `Settle`, `ChangedFileCheck.Compare`; link cases skip on Windows), `QuietPeriodsTests`, `MusicRereadTests` (WAV fixtures), `TrackFileTagTests`, `TaskQueueManagerTests` (badges only after a probe; one task per batch), `TaskRecipeRoundTripTests`, and in Infrastructure `MusicFileRereadTests`, `ItemOwningFileTests` and `ChangedFileQueueTests`.
