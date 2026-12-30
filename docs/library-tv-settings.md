# How a TV library shows its seasons and episodes

Three settings on a TV library (Libraries → Create or Manage → TV Show Settings) change how every client draws its shows. They are stored on `MediaLibrary` and take effect at once; nothing is scanned again.

| Setting | Column | Default |
|---|---|---|
| Use season titles | `UseSeasonTitles` | on |
| Episode Sorting | `EpisodeSorting` (Oldest first / Newest first) | Oldest first |
| Seasons | `SeasonsDisplay` (Show / Hide for single-season series / Hide) | Show |

(`EpisodeOrder`, on the same form, is not one of them: it says whose numbering the file names follow, see `docs/online-markers.md`.)

## What the server sends

`MediaDetailsVM` works the settings out for the page, so a client never reads the library:

- **`seasonName`** — a season's name: its own title, or `Season N` / `Specials` when the library doesn't use titles (`SeasonNames.Shown`). `title` stays the stored title, because the metadata editor edits and saves that. The show's `seasons[].title` is already the shown name. In lists (`LibraryItemVM`, `CollectionDetailsLibraryItemVM`) `seasonName` is null when titles are off, and clients fall back to the number.
- **`seasonsHidden`** — draw no season pills and no Seasons row. True for every show under Hide, and for a one-season show under Hide for single-season series.
- **`episodesOnShow`** — Hide, on a show with more than one season. The show's own `episodes` then holds every episode of every season, each with its `seasonId` and `seasonNumber`; a season or an episode of that show carries the flag too, so a client opens the show instead. Under Hide a one-season show opens on its season's page as always, which already lists everything.
- **`newestEpisodesFirst`** — list the episodes the other way round.

**`episodes` always comes in watching order**, specials last. Clients work out where Play starts (before the server's up-next answers) and Previous / Next from that list, so a newest-first list is turned round only where it is drawn. Play, Up next and Continue Watching never follow Episode Sorting.

## What a client draws

- A show with `episodesOnShow` is drawn as a season page is: the hero follows the selected episode, one row or list of episodes, no pills. Each episode says its season (`S2 E1`, `Specials E1`). The page's own actions (watched, rate) act on the show.
- A season or episode with `episodesOnShow` opens that show with the episode selected (a season: its first episode).
- Newest first keeps a show's specials last: regular episodes reversed, then specials reversed.
- With `seasonsHidden` on a one-season show there is no Show pill either, so the show opens on its season even when its own page was asked for.

In the web app: `utils/episodeListing.ts` (`listsEpisodes`, `episodesAsListed`), `openOnSeason` in `MediaDetailsPage`, and `acrossSeasons` on `EpisodeRail` / `EpisodeList`. Servers before these fields send none of them, and every client then draws a show as it always did.
