# Storage used and unused files

Settings → Storage has two cards: **Storage used**, what Vora keeps on disk by kind, and **Unused files**, below it. Both find their folders through `AppStorageFolderResolver` (`Vora.Application/Maintenance/AppStorageFolders.cs`), so an unset `StoragePaths` folder is measured and swept where files really go.

## Unused files

Vora names most of what it writes under the data folder after a database id. When a row goes away — an item or library deleted, or the database wiped and the server reinstalled with the data folder kept — the file stays. A few caches tidy themselves (the subtitle cache after a scan, the transcode and timeshift janitors, the 512 MB resized-artwork cap, log retention); nothing else ever compared the folders against the database. **Settings → Storage → Unused files** does.

### Using it

- **Scan for unused files** (`GET /api/admin/maintenance/unused-files`, admin only) lists, per kind of file, how many files nothing uses, their size, the folder and a few example names. Nothing is deleted.
- **Remove N files** asks for confirmation, then queues the **Remove Unused Files** task (`POST /api/admin/maintenance/unused-files/remove` → `ITaskQueueManager.QueueUnusedFileRemoval`, resource key `unused-files`, restored after a restart like every other task — `docs/task-resume.md`). The task scans again and deletes what is unused at that moment, so a file put to use since the preview is kept.
- There is no schedule. A weekly run would need a setting, and a new `ServerSetting` column means re-issuing the combined migration (`docs/database.md`).

`UnusedFileManager` (`Vora.Application/Maintenance`) does both; `IStorageReferenceRepository` (`StorageReferenceRepository`) answers what the database still points to.

### What counts as unused

| Kind | Folder | Unused when |
| --- | --- | --- |
| `Artwork` | `StoragePaths:CustomArtwork`, top-level files only | no text in the database contains `/api/artwork/custom/{name}` or `{folder}/{name}` |
| `ProfilePictures` | `StoragePaths:UserImages`, top-level | no text contains `/api/users/images/custom/{name}` or `{folder}/{name}` |
| `ScrubThumbnails` | `IVideoThumbnailStorageService.RootDirectory` | `{shard}/{itemId:N}` whose item is gone, or `{itemId:N}/{partId:N}` that no part's `ThumbnailSourcePartId` names (a part that is gone, or one a later pass grouped under another version; a folder a remaining sibling still shows is kept) |
| `DownloadedSubtitles` | `SubtitleStorePath.Resolve` | its path is no track's `ExternalFilePath` and its name is no track's id |
| `OriginalArtworkCache` | `StoragePaths:OriginalArtworkCache` | its name is not `PosterOverlayManager.OriginalArtworkCacheFileName` of any item's `OriginalPosterUrl` |
| `SubtitleCache` | `{transcode dir}/subcache` | `{partId}_{trackId}_{fp}.vtt` / `.failed` whose part is gone |
| `RemovedPlugins` | `StoragePaths:Plugins` | `*.deleted` (what an uninstall leaves; only `*.dll` loads) |
| `UnfinishedFiles` | several | `imagecache/**/*.tmp`, backup `*.tmp`, `fp_*.wav` in the fingerprint folder, `subcache/*.tmp` — older than a day |
| `Recordings` | `DvrStoragePath` or `StoragePaths:IptvDvr` | a `*_yyyyMMdd_HHmmss.ts/.mp4` (or `… (2).ts`, a second recording in the same second) whose path (either extension) is no session's `OutputFilePath` — **reported, never removed** |

Artwork and profile pictures are referenced by URL from many places — media items, albums, artists, collections, playlists, generated mixes, profiles, settings JSON, saved task recipes — and a hand-written list of columns would delete a file the day someone adds a column. So `FindReferencedNamesAsync` reads every `text`, `varchar`, `char`, `json`, `jsonb` and text-array column of every table in the current schema (`information_schema`), and for each runs `regexp_matches(col::text, '(prefix|…)([A-Za-z0-9_.%/+=~-]+)', 'g')`, filtered by `LIKE ANY` so only rows mentioning a prefix are searched. Prefixes are escaped for both. On QA (330 such columns, 29,580 artwork references) the whole pass takes about 3 seconds. A captured name is also kept URL-decoded and cut at its first `/`, so `x.jpg?v=2`, `x%20y.jpg` and `x.jpg/…` all keep their file.

### Safety rules

- Only names Vora itself writes are considered: top-level artwork named `media_…`, `coll_…`, `playlist_…`, `music_…` or `{guid}_overlay_…`, pictures named `profile_…`, `{shard}/{itemId:N}/` for thumbnails and downloaded subtitles, the cache naming for the subtitle cache. Anything else in those folders, dotfiles and unknown subfolders (`imagecache/` included) is left alone.
- A downloaded-subtitles or original-artwork folder that contains another storage folder (say `StoragePaths:Subtitles` pointed at the data folder itself) is not swept at all (`HoldsOtherStorage`) — those two kinds have no name pattern strict enough to trust in a shared folder.
- Anything written in the last hour (`UnusedFileManager.RecentlyWritten`) is skipped — a file saved just before its database row, or a recording in progress. A thumbnail folder counts as recent if any file in it is.
- Media Trash items still have their rows, so their files are kept.
- Removing artwork also removes its resized copies (`IArtworkThumbnailService.RemoveThumbnailsForSource`). Emptied thumbnail and subtitle folders are pruned.
- A file only an old backup points to is unused as far as the database knows. The confirmation says so: restore the backup first to keep it.
- A folder Vora can't read is logged and that kind stops where the error happened; the other kinds carry on.

## Storage used

`GET /api/admin/maintenance/storage-usage` (admin only, `?refresh=true` to measure again) returns `AppStorageUsageVM`: when it was measured, two totals kept apart — `applicationBytes` (Vora's files, the sum of the rows) and `databaseBytes` (PostgreSQL's `pg_database_size(current_database())` through `IDatabaseSizeReader`, which usually lives in its own volume) — and one row per kind (`AppStorageKind`, sent as a string) with its folder, file count and bytes, largest first. `AppStorageMeasurer` walks the folders; `AppStorageUsage` (a singleton) keeps the result.

| Kind | What it is |
| --- | --- |
| `Artwork` | `StoragePaths:CustomArtwork`: posters, backdrops, logos, episode fallback stills, home-video frames, collection, playlist and music art, and anything else in the folder that no other row takes |
| `PosterOverlays` | top-level files in the same folder with `_overlay_` in the name (the badge renders) |
| `ResizedArtworkCache` | `CustomArtwork/imagecache`, the resized artwork cache that keeps itself under 512 MB |
| `OriginalArtworkCache` | `StoragePaths:OriginalArtworkCache`, full-size posters kept to redraw overlays |
| `ProfilePictures` | `StoragePaths:UserImages` |
| `ScrubThumbnails` | the scrub-bar sprites and WebVTT (`IVideoThumbnailStorageService.RootDirectory`) |
| `DownloadedSubtitles` | `SubtitleStorePath.Resolve` |
| `SubtitleCache` | `{transcode}/subcache` |
| `LiveTvBuffer` | `{transcode}/timeshift` |
| `MusicAudioCache` | `{transcode}/audiocache` |
| `ActiveTranscodes` | the rest of the transcode folder (`TranscoderTempDirectory`, `/transcode` by default): the flat HLS files of streams playing now |
| `DvrRecordings` | `StorageRoots.IptvDvr` with the `DvrStoragePath` setting, the folder the recorder writes to |
| `Backups` | `IBackupManager.GetEffectiveDirectoryAsync` (the override if one is set) |
| `ConvertedBooks` | `StorageRoots.ConvertedBooks`, Kindle books turned into EPUB for the reader |
| `ComicPages` | `StorageRoots.ComicPages`, comic pages resized for reading, which keeps itself under 4 GB (`ComicPageCache`) |
| `ReadAlong` | `StorageRoots.ReadAlong`, timings and heard words of books, and the text of comic pages (`comics/`), that have left the library or changed |
| `Logs`, `Plugins`, `GuideCache`, `AudioFingerprints`, `EncryptionKeys` | `StoragePaths:Logs`, `Plugins`, `EpgCache`, `AudioFingerprints` and `DataProtection` |
| `Other` | anything else under the data folder (`StorageRoots.DataFolder`), such as an old `Metadata` folder or stray files |

**Every file counts once, in the most specific folder that holds it.** Each folder above is a root. A walk skips any subfolder that is another root, so `imagecache` is not in Artwork, `subcache` is not in Active transcodes, and Other skips every named folder wherever the settings put them. Two settings on the same folder count it once, for the first kind in `AppStorageMeasurer.Roots`. Folder links (symlinks, junctions) inside a root are not followed. Hidden files count.

A kind whose folder does not exist is left out; an empty folder shows 0. A folder that can't be read is logged (once per kind, with how many and the first) and skipped, and the rest of that kind and the other kinds still count; a backup folder that can't be opened leaves out only Backups. When the database size can't be read `databaseBytes` is null and the page says *Unavailable*.

**Cache.** Walking a big library's thumbnails takes a while, so a measurement is kept for 10 minutes (`AppStorageUsage.FreshFor`). `GET` returns it while fresh and otherwise measures; `?refresh=true` measures at once. Callers at the same time share one measurement, which runs on its own and is not cancelled when one caller goes away.

**Dashboard.** `GET /api/streaming/admin/system-stats` never waits for a walk: it returns the last measurement (`appStorageBytes`, `databaseBytes`, `appStorageMeasuredAt`, all null before the first) and starts a new one in the background when that one is older than 10 minutes. `diskTotalBytes` / `diskFreeBytes` are the drive holding the data folder. The Storage row reads *application total app · database total database · free space on that drive* (`48.2 GB app · 2.0 GB database · 1.2 TB free`), and its tone is the drive's free space: **Critical** under 5% free, **Low** under 15%, otherwise **Healthy**, however much of it is Vora's. The row opens the breakdown in place (fetched only when opened, never in the 5-second poll) with a link to Settings → Storage (`/admin/settings/storage`).

**Memory.** The same response carries the memory the server and PostgreSQL hold, read on every request (`Vora.Application/Admin/SystemMemory.cs`, `PostgresMemoryReader`), each with where the figure came from (`MemorySource`):

- **Server** (`serverMemoryBytes`): in Docker its container's cgroup, `memory.current` less `inactive_file` (`memory.usage_in_bytes` less `total_inactive_file` on cgroup v1; `CgroupMemory.InUse`), which is what `docker stats` shows and counts FFmpeg's transcodes; elsewhere the server process's working set. `ramUsageGb` (the Memory tile) is the same figure.
- **PostgreSQL** (`databaseMemoryBytes`, null when it can't be read): the server is in another container, so Vora asks PostgreSQL. When its user may read server files (a superuser, as the compose file's `POSTGRES_USER` is, or a member of `pg_read_server_files` with `EXECUTE` on `pg_read_file` and `pg_stat_file`), it reads its own container's cgroup the same way. Privileges and the file are checked first, so a refused read never puts an error in PostgreSQL's log. Otherwise, on Windows with the database on this computer (the installer's `VoraPostgres`), the private memory of the `postgres` processes plus the shared memory. Otherwise only the shared memory (`pg_shmem_allocations` when readable, else `shared_buffers`), marked *shared*.
- **Total** (`totalMemoryBytes`): what .NET reports the server can use, its container's limit or the computer's memory.

The row reads `Server 1.5 GB · PostgreSQL 850 MB · 32.0 GB total`, says where each figure came from on hover (`memoryHealth.ts`), and is **Elevated** from 75% of the total held by the two and **High** from 90%.

**Web.** `components/Admin/Storage/AppStorageBreakdown.tsx` is shared by the Storage tab and the Dashboard: a stacked bar (the eight largest kinds in token colours, the rest in `--vora-border-strong`), a row per kind with what it is and whether it comes back, the folder, file count, size and share of the application total; above them the **Application** and **PostgreSQL database** totals side by side, *Measured N minutes ago* and **Refresh**. Labels and descriptions are in `storageKinds.ts`.

## Tests

`UnusedFileManagerTests` builds every folder in a temp directory and checks each kind, the recent-file and dotfile rules, that a scan deletes nothing, and that recordings are never removed. `PostgresStorageReferenceTests` checks the column search finds references in plain text, `text[]` and JSON columns and cuts query strings. `StorageReferenceRepositoryTests` covers the regex and `LIKE` escaping, and `OriginalArtworkCacheFileNameTests` the cache naming shared with the overlay code. `StorageTab.test.tsx` covers the admin card. `AppStorageMeasurerTests` builds the folders in a temp directory and checks the artwork, overlay and resized-cache split, the transcode subfolders, nested and shared folders counted once, Other skipping named folders, missing and empty folders, the database total kept apart from the files, and that an unreadable folder or backup folder stops only its own kind (the permission test runs only as a non-root Unix user). `AppStorageUsageTests` covers the 10-minute cache, refresh, one shared measurement and the Dashboard never waiting. `PostgresDatabaseSizeTests` reads the size from a real database. `AppStorageBreakdown.test.tsx` and `DashboardPage.test.tsx` cover the web side.
