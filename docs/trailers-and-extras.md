# Trailers and extras

A movie, show or season has two kinds of trailer and extra:

- **Linked videos** (`MediaVideo`: `VideoKey`, `Site`, `Type`, `Name`, `IsOfficial`): videos the metadata provider lists, stored as links. Vora keeps YouTube links only, and a client plays them in YouTube's own player.
- **Local extras** (`MediaExtra` with its `MediaPart`): video files in the library, found by the scanner and streamed like any other video.

`GET /api/media/{id}` returns an item's own `videos` and `extras`. The web's season page adds its show's after them (see Clients).

## Vora never downloads trailers

Vora does not fetch video files from YouTube or any other site. Saving a YouTube video breaks YouTube's terms of service, and the trailer belongs to its studio. A linked video stays a link, and a file in the library is one the server's owner put there.

Don't add a downloader (yt-dlp or the like), a "save this trailer to the library" action, or a plugin that does either. The only legal way to get trailer files would be a licensed trailer feed, and Vora has none. To have trailers that play on every client, Roku included, the owner puts the files in the library themselves (see Local extras).

## Linked videos

### Movies and shows

These come with the title's own metadata answer (`MetadataResult.Videos`). TMDb asks with `append_to_response=videos`, and `TmdbMetadataProvider.MapVideos` keeps YouTube results only. `MetadataMappingService.ApplyTextMetadataAsync` hands them to `ApplyVideosAsync`.

### Seasons

TMDb lists a season's own trailers on `tv/{id}/season/{n}`. That is the same request the episode batch already makes for the season's episodes, so asking for its videos costs nothing extra:

- `TmdbMetadataProvider.SeasonAsync` fetches the season with `append_to_response=credits,videos` and caches it by show and season number (`TmdbSeason`: poster, overview, episodes, videos). The provider is transient, so the cache lasts for one scope, which is one show's refresh.
- `FetchSeasonEpisodesAsync`, `FetchEpisodeMetadataAsync`, `FetchSeasonMetadataAsync` and `FetchSeasonVideosAsync` all read that one document. `FetchSeasonMetadataAsync` carries the videos too, so refreshing a season on its own keeps them.
- `IMetadataProvider.FetchSeasonVideosAsync` defaults to null. TVDB doesn't implement it, so a TVDB library's seasons get no linked trailers. TMDb is not used as a fallback there, because TVDB and TMDb can number seasons differently (anime most of all) and a fallback would attach the wrong season's trailer.

**When they're fetched.** During a show's metadata refresh (`MetadataManager.RefreshItemMetadataAsync`), after the show's text is saved, `RefreshSeasonVideosAsync` asks for:

- every season never refreshed before (`LastMetadataRefresh == null`, so a new season on a routine scan), and
- every season on a forced refresh.

Seasons in Media Trash (`MissingSince`) are skipped. The list is taken **before** `ProcessTvSeasonsAsync` stamps the seasons, or no season would ever count as new. A season that fails is logged and the others go on.

Existing servers fill their seasons with **Refresh Metadata (replace all)** on a TV library, or **Refresh** from a show's title menu.

`MetadataFetchService.GetSeasonVideosAsync` picks the library's metadata provider and gives it the show's TVDB id (TVDB libraries) or TMDb id. It returns null for a title kept local (`StaysLocal`: home video libraries, and titles with the `"Unmatched"` lock) and for a show without the id.

### Applying them

`MetadataMappingService.ApplyVideosAsync(item, videos)` is the one place a list of linked videos becomes rows, for titles and seasons alike:

- the library's `FindExtras` off: nothing is stored;
- `OnlyShowTrailers` on: only videos whose `Type` is `Trailer`;
- trailers first, then official ones;
- matched by `VideoKey`: new keys are added, known ones updated, and keys the provider no longer lists are removed. A taken-down trailer disappears on the next refresh that asks.

It doesn't save. The caller does (`RefreshSeasonVideosAsync` saves after each season).

## Local extras

### Which files are extras

`VoraLocalMediaScannerProvider.IsExtraFile` marks a video as an extra when:

- its name ends in a suffix from `ExtraFileSuffixes` (`-trailer`, `-featurette`, `-behindthescenes`, `-deleted`, `-interview`, `-scene`, `-short`, `-clip`, `-other`, `-extra`, …), or is `sample`; or
- its folder is one of `ExtraFolderNames`: `Trailers`, `Extras`, `Featurettes`, `Behind The Scenes`, `Deleted Scenes`, `Interviews`, `Scenes`, `Shorts`, `Clips`, `Samples`, `Other`.

`DetectExtraType` gives the type from the same suffix or folder (`Trailer`, `Featurette`, `BehindTheScenes`, …). The display name comes from `ExtraNames` when the details are read (`docs/movie-file-names.md`, Naming an extra).

### Where an extra attaches

- **Movie**: to the film in its folder (`AttachLocalExtraAsync`).
- **TV**: `IngestTvExtraAsync` finds the show folder (`GetTvShowFolder`), then `SeasonOfExtra` walks up from the extra to the show folder and takes the first folder `EpisodeFileNames.SeasonOfFolder` reads as a season. `AttachTvShowLocalExtraAsync` puts the extra on that season when the library has it, and otherwise on the show.

| File | Attaches to |
|---|---|
| `Show (2008)/Show-trailer.mkv` | the show |
| `Show (2008)/Extras/Making Of.mkv` | the show |
| `Show (2008)/Season 02/Show S02-trailer.mkv` | season 2 |
| `Show (2008)/Season 02/Trailers/Season Two.mkv` | season 2 |
| `Show (2008)/Season 3/Featurettes/Cast.mkv` | season 3 |
| `Show (2008)/Specials/Trailers/Teaser.mkv` | season 0 (Specials) |
| `Show (2008)/Season 09/Teaser-trailer.mkv`, no season 9 in the library | the show |

A scan ingests a folder's episodes before its extras, so a season that is new in the same scan already exists by the time its extras attach.

### Moving extras an older scan put on the show

Before this, every TV extra went on the show, season folders included. At the start of every TV scan (the folder scan `ProcessTvDirectoriesAsync` and the library workflow's `DiscoverTvScanUnitsAsync`, after the episode-range repair), `MoveSeasonFolderExtrasToTheirSeasonsAsync` moves them:

- `GetTvShowExtraFilePathsAsync` lists the files of every extra attached to a show in the library;
- `SeasonOfExtra` finds the ones that sit inside a season folder;
- `MediaRepository.MoveTvShowExtrasToSeasonsAsync` points each one at that season of the same show. A season in Media Trash is used only when the show has no present season with that number, and an extra whose season isn't in the library stays on the show.

A file is moved once: after the move it is no longer a show extra, and a scan with nothing to move makes no database write.

## Order: local files first

A file in the library always comes before a link. Every client follows the same rules:

- **The server's order.** `GET /api/media/{id}` sends local extras in the enum's order: `Trailer`, `Featurette`, `BehindTheScenes`, `DeletedScene`, `Interview`, `Scene`, `Short`, `Clip`, `Sample`, `Other`, then by title. The order comes from `MediaExtraType` (`MediaDetailsQuery.ExtraTypeOrder`, `array_position`), never from the stored text. `ExtraType` is stored as a string, so sorting the column itself put `Trailer` last. Linked videos come trailers first.
- **The Extras row.** Local extras, then linked videos.
- **The Play trailer button** beside Play. It plays the first local `Trailer` extra. Only without one does it open a linked video: the first trailer, else the first video. It is hidden when there is neither, and it shows for a local trailer alone.

| Client | Extras row | Play trailer |
|---|---|---|
| Web and Desktop | `MediaExtrasRow` | `MediaDetailsPage` (`usePlayLocalExtra`, shared with the row) |
| Android (TV and phone) | `buildExtraRow` | `localTrailerExtra()` before `linkedYouTubeTrailer()` |
| Apple TV | `extraEntries` | `trailerAction` |
| iPhone and iPad | `MediaExtraEntry.entries` | `trailerAction` |
| Roku | local extras only | local trailer only |

## Clients

- **Web and Desktop**: the details page shows the item's linked videos and local extras in one row (`MediaExtrasRow`, `VideoCard`). A local trailer can play once in place of the hero's backdrop (`useBackdropTrailer`, `docs/frontend-client-ui.md`); a linked video never does.
- **Every client's season page** shows the season's own trailer and extras, and on the TV apps they follow the season picked on the page.
- **The web's season page** lists its show's trailers and extras after the season's own, and its Play trailer and backdrop trailer fall back to the show's trailer file (`trailersAndExtras` in `MediaDetailsPage`). A one-season show opens straight on its season, so without this a trailer at the top of its show folder was only on the show page behind the Show pill. When the show page and a season page share the trailer file, the backdrop trailer plays on from one to the other (`docs/frontend-client-ui.md`).
- **Roku** can't play YouTube, so on Roku only local trailers and extras play. Local files are the way to give a Roku viewer a trailer.

## Tests

| What | Where |
|---|---|
| Season videos from the episode batch's one request, YouTube only | `tests/Vora.Application.Tests/Metadata/SeasonEpisodeProviderTests.cs` |
| Which seasons are asked, filtering, removal, titles kept local | `tests/Vora.Application.Tests/Metadata/SeasonBatchedEpisodeRefreshTests.cs` |
| Season of an extra, the repair on both scan paths | `tests/Vora.Application.Tests/Scanner/VoraLocalMediaScannerProviderTests.cs` |
| Season first, show when the season is missing | `tests/Vora.Application.Tests/Media/MediaIngestionServiceTests.cs` |
| The move against Postgres | `tests/Vora.Infrastructure.Tests/Postgres/PostgresSeasonFolderExtraTests.cs` |
| Local extras trailers first, by the enum's order | `tests/Vora.Infrastructure.Tests/Postgres/PostgresMediaDetailsTests.cs` |
| The web's Play trailer: local file first, then the link | `src/Vora.Web/src/pages/Client/Media/MediaDetailsPage.test.tsx` |
