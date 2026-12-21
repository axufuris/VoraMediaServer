# Episode file names

How the TV scanner decides which episode a file is. `EpisodeFileNames` (`Vora.Plugins/Providers/Local`) reads the name and places the file; `VoraLocalMediaScannerProvider.IngestTvFileAsync` uses the placement for every new file, the folder watcher's single-file scan included.

## The order

1. **The library's pattern.** The `ScannerRegex` an admin wrote, or `LocalScannerPatterns.TvEpisode` when none was written (a stored copy of an older built-in default reads as the current one, `EffectiveTvEpisode`). When it reads a season and episode, that is final: the numbers, the range, the title and the air date all come from it. Every Sonarr name in the `Show (Year) - S01E01 - Title [quality]` style is read here, the same way as before.
2. **Any common naming** (`TvEpisodeAnyNaming`, adapted from [jc21's tvshowregex](https://github.com/jc21/tvshowregex)). Explicit markers: `S01E01`, `s01x01`, `1x01`, `Season 1 Episode 1`, `Series 1 Episode 1`, `S01 EP01`, and their ranges. An explicit marker may start the name (`1x01 - Pilot`, `S02E09`); anything else needs a show name before it, so the `12` of `12 Monkeys` is never a number. The **first** marker counts, so a `.1920x1080` later in the name cannot overwrite `S01E01`.
3. **The `.nfo` beside the file** (`LocalNfoReader.ReadEpisodeNumbers`): `<season>` and `<episode>` of its `<episodedetails>`, the lowest to the highest episode for a multi-episode file. Sonarr, Kodi and Jellyfin write these. It is read **whatever the library's local metadata setting is**, because it only places the file; titles and the rest still follow that setting (`docs/local-metadata.md`).
4. **Guesses**, used only when nothing above gave numbers:
   - a bare `101` or `1.01` (season 1, episode 1);
   - an absolute number (`001`, `Ep01`, `Episode 001`, `E001`), as that episode of the folder's season;
   - an air date (below);
   - a number that starts the name (`05 - Title`), only inside a season folder, so a show called `24` is not episode 24.
5. **Nothing to go on**: the file is left out and a warning names it. It used to be filed as season 1 episode 1, so every unreadable file in a show became another version of S01E01 (issue #103).

**Season**: from the name; otherwise from the folder (`Season 2`, `Season 02`, `season.3`, `Series 4`, `Specials` is 0, `SeasonOfFolder`); otherwise 1.

**Titles of release names**: `Place` cleans the title only when the whole file name has no spaces (`ReleaseNames.EpisodeTitle`). Dots and underscores become spaces, the title ends at a release tag (`1080p`, `WEB-DL`, `x264`, …), and single letters are joined back (`S.N.A.F.U.`). So `Severance.S01E01.Good.News.About.Hell.1080p.WEB-DL` is titled "Good News About Hell". A name with spaces keeps its title exactly as written: `Mr. Robot (2015) - S01E01 - eps1.0_hellofriend.mov` stays `eps1.0_hellofriend.mov`. `Read` itself returns the raw title, which the jc21 cases compare against. The scanner reads names without their extension, so the any-naming pattern's optional extension is limited to video extensions; it used to be any 2–4 characters, which took the last word of `Severance.S01E01.Good.News.About.Hell` ("Hell") for an extension.

**Air dates** (`ParseAirDate`): `2024-01-15`, `2024.01.15`, `2024_01_15`, `15-01-2024` and `01-15-2024` (a day over 12 decides which is which; `03-04-2024` cannot be told apart and is not used), `Jan 15 2024`, `January 15, 2024`. A file with only a date becomes episode `yyyymmdd` (20240115) of its folder's season, or of the year outside a season folder. Every day is its own episode, sorted by date, and a provider never matches it to a numbered episode by mistake.

## What the default pattern reads

`TvEpisode` is the first step and it was widened, not replaced:

| Name | Read as |
|---|---|
| `Show (2021) - S01E01 - Title [WEBDL-1080p][EAC3 5.1]-GRP` | S01E01, "Title" |
| `Show - S01E01 - 001 - Title` | S01E01, absolute 1, "Title" |
| `S05E09-E10`, `S06E17 - E18`, `S06E17E18`, `S02E01-E02-E03` | ranges, as before |
| `S01E01-S01E02`, `S01E01-02`, `S01E01 & S01E02`, `S01E01+E02`, `S01E01_E02` | ranges (new: `& S01E02` used to read as episode 2, `-02` as an absolute number) |
| `Show - S01E01 - 2024-01-15 - Title` | S01E01 on 2024-01-15, "Title" (new: the year used to be an absolute number) |
| `Grey's Anatomy - S14E09 - 1-800-799-7233` | the whole title (new: `1-` used to be taken as an absolute number) |
| `2024-01-15 - Title` | that date, "Title" |
| `2024-01-15 - 001 - Title` | that date, absolute 1, "Title" (new: "001 - Title" used to be the title) |

## The library setting: Automatic or a custom pattern

Admin → Libraries → a TV library → **Episode file names** (`EpisodeFileNamesFields`; movie and music libraries keep the plain regex box).

- **Automatic** stores no pattern (`ScannerRegex` null) and reads with the current default, so a later change to the default reaches the library without a migration. `LibraryManager` stores null for a blank pattern and for any built-in one (`LocalScannerPatterns.IsBuiltInTvEpisode`, the current default or a retired one), and `GetLibraryByIdAsync` shows a stored built-in pattern as null, so those libraries open on Automatic.
- **Custom pattern** is tried first; a name it doesn't read still goes through the automatic steps. Saving one the scanner couldn't use is refused with the reason (`EpisodeFileNames.ProblemWith`): not a valid regular expression, or no `Episode` or `AirDate` group. A stored pattern that fails anyway (saved before the check) is skipped with a warning and the library reads automatically.

## Check my files

`POST /api/libraries/episode-names/preview` (admin, `{ folderPaths, scannerRegex, excludeFilters }`) runs the reading over the folders without changing anything (`ILocalMediaScannerProvider.PreviewEpisodeFileNamesAsync`). It skips extras and excluded files, checks up to 50,000 files, and returns:

- counts read from the name, from the `.nfo`, guessed, and unplaceable, plus any `patternProblem`;
- for a custom pattern, how many files Automatic would leave out and how many it would place differently, so the page can offer **Use Automatic**;
- up to 150 files with their episode, title and how they were read, unplaceable ones first, paths relative to the library folder.

The page's form is checked, not the saved library, so a pattern can be tried before saving. Episode numbers made from an air date show as the date.

## When a scan leaves files out

A file nothing can place is left out (above), and the scan tells the admin once: `IMediaIngestionService.ReportUnreadableEpisodeFilesAsync` raises a warning in the admin notification bell naming the library, the count and one file, pointing at **Check my files**. It is deduplicated per library while unread (`{"kind":"unreadable-episode-files","libraryId":...}`), so nightly scans don't pile up notices. The library scan's discovery reports every such file once and leaves them out of the scan units; show, season and episode scans report after their pass; the folder watcher reports the one file.

## Files an older scan stacked on S01E01

Every TV scan (library, show, season, episode and the parallel library scan's discovery) runs `SeparateFilesStackedOnTheFirstEpisodeAsync` before it repairs ranges and lists new files:

- It looks only at files stored on season 1 episode 1 (`GetFirstEpisodeFilePathsAsync`) inside the folders being scanned.
- A file whose name or `.nfo` now places it elsewhere is taken off (`RemoveMediaItemByPathAsync`; the episode is removed with its last file) and dropped from the known files, so the same scan ingests it as a new file, as the episode it is, with metadata.
- A file that reads as S01E01 stays, as does one still unreadable. A file that is gone from disk is left for Media Trash.

A library scanned before this change is repaired by its next scan, with nothing to delete or re-add.

## Plex's optimized copies

Files under a `Plex Versions` folder (Plex's Optimize copies, `Plex Versions/Original Quality/…`, `Plex Versions/Optimized for TV/…`) are left alone by every scan and by the folder watcher, in any library and whatever the exclude filters say (`LibraryFileFilter.IsPlexOptimizedCopy`). They are re-encodes Plex makes and deletes on its own, and they turned up as extra versions of an episode or a film. One added before this stays until it is removed; one an older scan stacked on S01E01 is taken off by the repair and not added again.

## Duplicates that are stacked episodes

The duplicates page groups the files of one item. When an episode's files are named as different episodes (`MediaDedupeManager.DifferentEpisodesNamed`, read the automatic way, explicit markers only), the group carries `EpisodesInFileNames` and the page says they aren't copies and that the next library scan adds each as its own episode, rather than leaving the admin to delete the "extra" ones. Movies have the same warning for differing years (`YearsInFileNames`, see [`movie-file-names.md`](movie-file-names.md)).

## Ranges of known files

`RepairEpisodeRangesAsync` reads the range of every known file (explicit markers only) and `SetEpisodeEndNumbersAsync` records it only on the episode the file **starts** at (`EpisodeRange(FirstEpisode, LastEpisode)`), so a file still stacked on S01E01 cannot stretch that episode's range.

## Files holding several episodes

A refresh of an episode with a range looks up every episode in it (`MetadataFetchService.FetchEpisodeRangeAsync`, at most `EpisodeRangeMetadata.MaxEpisodes` = 10) and merges them (`EpisodeRangeMetadata.Merge`): the titles joined with ` / ` ("Abner Come Home / Pigs Is Pigs"; the same title twice is written once), the plots as paragraphs, the runtimes added only when every episode has one, the ratings averaged, the guest cast of all of them; the ids, air date and still stay the first episode's. TMDB and TVDB answer from the season's episode list the refresh already asked for, so a range costs no extra request; an episode missing from it is asked for on its own. When the provider knows only the first episode, the file keeps that episode's metadata. A title locked by hand stays.

An NFO beside such a file holds one `<episodedetails>` per episode, picked by its `<episode>` number (`LocalNfoReader.ReadEpisodeRange`, used by the scanner and by `LocalMediaPlace` through `LocalMediaSourceDto.EndEpisodeNumber`); an NFO with a single entry keeps that title. A range that grows (`SetEpisodeEndNumbersAsync`, `WidenEpisodeRangeAsync`) clears the episode's `LastMetadataRefresh`, so the next scan merges again. Episodes with a range last refreshed before the merge existed (`EpisodeRangeTitles.MergedSince`) are cleared the same way at startup and their libraries get a metadata refresh (`ForgetMetadataOfEpisodeRangesRefreshedBeforeAsync`), once.

## Tests

- `EpisodeFileNameTests`: every line of jc21's `cases.txt`, copied verbatim to `tests/Vora.Application.Tests/Scanner/tvshowregex-cases.txt`. Two lines put an absolute number before the `S01E01` marker; the default reads those first and keeps no absolute number, which the test lists. Also Sonarr names that must read as they always have, numeric titles, every range form, a custom pattern deciding first, the placement order, season folders and dates.
- `VoraLocalMediaScannerProviderTests`: a Sonarr-default season becomes one episode per file; an `.nfo` places a name without numbers with local metadata off; an unreadable file is left out; stacked files are separated while a real S01E01 stays.
- `EpisodeRangeTests`: a range is recorded only where its file starts; the first-episode query.
- `MultiEpisodeFileTests`, `LocalMetadataImportTests` and `PostgresMultiEpisodeRepairTests`: the merged title, plot and runtime from TMDB, TVDB and the NFO, the measured length kept, and the startup repairs.
- Before merging, the change was run over every episode file name on the QA server (25,130): the same season, episode and range for each, nothing taken off S01E01, and 7 numeric titles read in full.

Thanks to jc21 for the issue, the naming survey and the test cases this is built on.
