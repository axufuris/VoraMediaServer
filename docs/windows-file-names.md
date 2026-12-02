# File names on Windows (audit)

**Status: audit done 2026-12-01. The backup items and `SafeFileName` landed in #383 (2026-12-02); the name fixes are the next PR; the rest waits as noted.** Part of [`windows-installer.md`](windows-installer.md). Vora has only ever run on Linux, where a name can hold almost any character. This is every place the server builds a file, folder, zip-entry or download name, and what would break on Windows. Most of the fixes help Docker too, and they should go in **before** any Windows code.

**How it was done.** Two read-only passes over `src/` (about 50 files write to disk; 111 `Path.Combine` calls): `Vora.Application` + `Vora.Api` + `Vora.Domain`, then `Vora.Infrastructure` + `Vora.Plugins`. Findings marked **verified** were re-read in the code afterwards; the rest are as the audit reported them and need a second look when fixed.

## The rules

1. Forbidden in a name: `< > : " / \ | ? *` and control characters 0 to 31.
2. Reserved device names, any case, with any extension: `CON PRN AUX NUL COM1-9 LPT1-9`.
3. A name must not end in a dot or a space (Windows strips it, so the stored name no longer matches the file).
4. Names that differ only by case are one file on Windows.
5. 255 characters per component, about 260 for the whole path.
6. **`Path.GetInvalidFileNameChars()` is not portable.** On Linux it returns only NUL and `/`; on Windows the full set. A name sanitised on a Linux server keeps `:` and `?`, then fails the moment it is copied, restored or read on Windows.
7. `..`, `/`, `\` or a drive prefix in a name that comes from outside (a zip, an upload, a URL) is a path traversal, whatever the OS.

## The one helper to add

`SafeFileName` in `Vora.Application/FileSystem/`, beside `SafePathResolver`. It always applies the Windows set, on every OS, because names travel (the database, backups, copied folders, Samba shares). **Decided 2026-12-01: keep the text people meant**, so nothing is dropped or replaced with `_`:
- The nine forbidden characters become their full-width lookalikes (`:` to U+FF1A, `?` to U+FF1F, `*` U+FF0A, `"` U+FF02, `<` U+FF1C, `>` U+FF1E, `|` U+FF5C, `\` U+FF3C, `/` U+FF0F). They read the same, every mainstream font has them, and NFKC normalisation turns them back into the originals.
- Control characters 0-31 are removed; trailing dots and spaces trimmed; a reserved name before the first dot (`Con.Air`) gets U+2024 for that dot, which looks identical; never empty.
- Capped by UTF-8 bytes (a lookalike is 3 bytes), ending in `…` when cut.
- Where a user gave the name, keep it visible: an uploaded backup is stored as `vora-backup-<stamp>-uploaded-<their name>.zip` and listed by their name; DVR files keep spaces and add ` (2)` only on a clash; plugin uploads are stored safely, never refused for their name.
- Landed in #383 with the backup fixes; uploaded backups already work this way. The DVR, plugin, collection-artwork and delete-by-URL fixes follow in the next PR.
- Tests: the cases above, plus a source-scan test that fails when `GetInvalidFileNameChars` or `GetInvalidPathChars` appears outside the helper.
- `SafePathResolver` also rejects `:`, control characters and reserved names (it rejects `/`, `\`, `..` and rooted names today, and checks containment with an ordinal prefix).

## Fix before Windows (names that break or travel badly)

| Where | What happens | Fix |
|---|---|---|
| `DvrRecordingService.cs:137` (**verified**) | Recording file is `{title}_{yyyyMMdd_HHmmss}.ts`, the title from the EPG, sanitised with `GetInvalidFileNameChars`. A Linux title like "NCIS: Los Angeles" keeps its colon; the path is stored in `IptvRecordingSession.OutputFilePath` and in backups. No length cap. A title such as `Con.Air` becomes a device name. Two recordings of one title in the same second share a file (`FileMode.Append`). | `SafeFileName`, a length cap, the session id in the name |
| `BackupManager.cs:504` `SanitizeFileName` (**verified**) | Same non-portable call on uploaded backup names. Uploads need not be called `vora-backup-*.zip`, so the list and the prune never see them. | Name uploads server-side as `vora-backup-<stamp>.zip` |
| `CollectionArtworkService.cs:64` (**verified**) | `coll_{id}_{kind}_{guid}{ext}` where `ext` is whatever the client's file name ends in, with no content check. `.jpg:stream` makes an NTFS alternate stream, `<>"\|?*` throws on Windows, a trailing space is stripped but kept in the stored URL. Any file type is written. | `ImageContentValidator.DetectImageExtension` on the bytes, as `ArtworkService` and `PlaylistImageStore` already do |
| `PluginManager.cs:175` (**verified**) | `Path.Combine(pluginsPath, file.FileName)`, only `.dll` is checked. `..\x.dll`, `../x.dll` and a rooted name write anywhere. Case-only duplicates differ on Linux and collide on Windows. A loaded DLL is locked on Windows, so re-uploading fails until restart. | `Path.GetFileName`, `^[A-Za-z0-9._-]+\.dll$`, `SafePathResolver` |
| Delete-by-URL: `ArtworkService.cs:178` (**verified**), `CollectionArtworkService.cs:118`, `MediaManager.cs:340`, `MetadataMappingService.cs:678`, `PosterOverlayManager.cs:335, 432` | `url.Split('/').Last()` then `Path.Combine`, no containment check. On Windows a stored `..\..\x.jpg` leaves the folder. The URLs come from the database, admin-edited posters and a restored backup. | all through `SafePathResolver.ResolveContainedFilePath` (`UserProfileImageService` and `PlaylistImageStore` already do) |
| `PosterOverlayManager.cs:346-373` | Original-artwork cache file named from the flattened URL path: no length cap, a name that is `nul` is a device, a trailing dot is lost. | SHA-256 name plus extension, as `MediaIngestionService.cs:623` does |

## Backup restore trusts the zip (fixed in #383)

The backup endpoints are admin-only, so none of this needs an outside attacker, but a restore takes names and paths straight from the zip. These matter on Docker too.

| Where | Problem | Fix |
|---|---|---|
| `SettingsSections.cs:112` (**verified**) | DataProtection key restore writes any file name listed in `index.json`, with no extension check. A stray `.xml` in the key folder can break the key ring. | accept only `key-<guid>.xml` |
| `MediaEditSections.cs:298-309` (**verified**) | A restored downloaded-subtitle row keeps `ExternalFilePath` as written; `File.Exists` is the only test, so a crafted zip can point a row at any file the server can read. A Linux path never exists on Windows, so these rows are skipped. | store the path relative to the Subtitles root; re-resolve under it |
| `IptvSections.cs:127-136` (**verified**) | Same for a recording's `OutputFilePath`; `DeleteSessionAsync` (`IptvRepository.cs:464`) then deletes that path, and the DVR worker converts `.ts` files. | require the path inside the DVR folder, or store the name only |
| `MediaEditSections.cs:36-56` | Library definitions restore `FolderPaths` verbatim. A Linux backup writes `/media/...` roots onto Windows, and a later edit can treat every part as orphaned. | skip or warn on roots that do not exist; offer a path mapping |
| `MediaEditSections.cs:433-462` | Records match parts by `FilePath` with `Ordinal`, so `D:/x` and `D:\x` never match. It falls back to content identity, which has no paths. | normalise separators; compare case-insensitively on Windows |

Good news: the DataProtection keys are not DPAPI-bound, so they move between hosts, and the zip entry names are constants that are never extracted to disk (no zip-slip).

## Fix alongside

- **Dates in names use the current culture.** `BackupManager.cs:94`, `LogFileSink.cs:137, 151` (**verified**), `DvrRecordingService.cs:138`, `LogManager.cs:50`. Docker runs invariant; Windows uses the OS culture, and a Thai or Arabic setting writes a non-Gregorian year into `vora-2569....log` and `TryParseExact(..., null, ...)` then misreads it. `LocalImageSharpOverlayProvider.cs:161-173` hashes decimals and file times the same way, so overlays regenerate per culture. Use `CultureInfo.InvariantCulture`.
- **Backups are pruned by `CreationTimeUtc`** (`BackupManager.cs:489`, **verified**; also `:193`, `MediaDedupeManager.cs:502`). Windows resets creation time on copy, so the newest backup can be pruned after a move. Use the UTC stamp in the name.
- **Case and separators in stored paths.** Ordinal comparisons in `FileSystemBrowserService.cs:294-306` (**verified**), `MediaRepository.cs:1446-1486` (EF turns these into case-sensitive Postgres), `VoraLocalMediaScannerProvider.cs:108, 646, 1008`, `ArrWebhookProviderBase.cs:87, 109`, `MediaAnalyzerManager.cs:357-403`. Compare case-insensitively on Windows. `LibraryManager.cs:166` is the reverse: case-insensitive everywhere.
- **Webhook fallback.** `MediaWebhookPathResolver.cs:97-105` joins reported segments without the `Inside()` check the mapped branch has; a `C:` or `\\host` segment could replace the root. Reported, not run; reject `:` and re-check.
- **Folder walks.** `ResilientDirectory.cs` uses the legacy `Directory.GetDirectories/GetFiles` and follows junctions (a cycle guard is in: a folder already on the path from the root is not entered again). On a drive-root library `System Volume Information` throws every pass, and `PollingFolderWatcherProvider.cs:125-130` (**verified**) then calls every pass incomplete. Skip hidden, system and reparse-point folders (`$RECYCLE.BIN` too).
- **File locking.** Windows will not delete or overwrite a file another process has open, and Linux does. Sites: `ArtworkThumbnailService.cs:164`, `FFmpegVideoThumbnailGeneratorService.cs:151`, `DvrPostProcessingWorker.cs:137` (`File.Delete` of the original; a failure re-converted the recording every minute, fixed: the row moves to the `.mp4` and the `.ts` is left with a warning), `IptvRepository.cs:464`, `DvrManager.cs:256`, `BackupManager.cs:154, 397, 405, 495`, `VideoFrameArtworkService.cs:180`, `IptvManager.cs:815-850` (no retry; `TimeshiftCoordinator` has one). Open readers with `FileShare.ReadWrite | Delete`, and retry deletes.
- **NFO reading.** `LocalMediaFolders.cs:55` used `File.OpenRead`, so an NFO Sonarr or Kodi has open was skipped with a warning (fixed: opened with `FileShare.ReadWrite | Delete`).

## Checked and safe

Every variable part is a Guid, integer, hash, date or constant, or is whitelisted:
- artwork, playlist, profile, music and video-frame images; the resized-artwork cache (`<SHA-256>.jpg`); poster overlays; video-thumbnail sprites;
- the subtitle cache and downloaded subtitles (`{Guid}.vtt`, extension whitelist), the audio cache, fingerprint files;
- transcode temp files and HLS segments, timeshift folders, live-segment folders, the storage write check;
- log files (apart from the culture point), zip entry names, the EPG cache;
- bundled assets: 2,717 files under the source projects and 205 shipped poster assets were scanned for illegal characters, reserved names, trailing dots and case duplicates, and none were found.

## Unclear, needs a test on Windows

- Whether a reserved name inside `SafePathResolver` is caught by `GetFullPath` plus the prefix check.
- Whether ffmpeg and comskip handle paths over 260 characters (.NET itself does).
- Whether ffmpeg's interactive pause keys over redirected stdin work on Windows (`FFmpegTranscodeService.cs:438`).
- Whether the folder watcher's 5-second wait outlasts Windows copy locks (`FolderWatcherService.cs:125`).
- `LocalMediaAssets.NamedFile` case sensitivity for local artwork.

## Separate bugs the audit noticed

Not Windows-specific and not run: `SubtitleSearchManager.cs:93-106` deleted the converted file when the provider already returned `vtt` (fixed: the staged download is `{trackId}.download.{ext}`); `DvrPostProcessingWorker.cs:251` overwrote and then deleted any `comskip.ini` the user keeps in the DVR folder (fixed: Vora's ini is `<recording>.comskip.ini`).

## Order

1. #383 (merged): backup-restore validation, upload names, pruning, `SafeFileName`.
2. Next: the DVR, plugin, collection-artwork, delete-by-URL and original-artwork-cache names, the culture fixes, and a source-scan test that keeps `GetInvalidFileNameChars` out of the code.
3. Then: the two side bugs, a loop guard for the folder walk, and sharing flags on readers.

Windows-only checks wait for the installer: `SafePathResolver` refusing `:` (recordings made on Linux have `:` in their names and are served through it), case-insensitive path comparisons, skipping `System Volume Information` and `$RECYCLE.BIN` (on Linux, skipping hidden or symlinked folders would break libraries), the webhook fallback check.
