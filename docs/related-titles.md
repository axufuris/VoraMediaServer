# Related titles

The rows at the foot of a movie, show or season page, and on the Up next screen when a video ends: the rest of the title's collections, then similar titles from the library. `RelatedTitlesManager` picks both; `RelatedTitlesRepository` reads them.

## The rows

1. **More in {collection}**, up to three (`MaxCollections`):
   - The automatic collection (TMDB's, `SystemGenerated`) comes first, then the others, smallest first. TMDB has collections for movies only, so a show gets rows from collections somebody made or synced.
   - A collection an admin hid, one that is out of season, and automatic ones in a library that turned them off (`MinimumCollectionSize` 0) are left out. An automatic collection *below* the library's minimum size still gets a row: two films of a trilogy are worth linking even when the pair is too small to list on the Collections page.
   - A collection whose titles all show in a row above is skipped.
2. **Similar Movies** / **Similar Shows**, last, without anything the rows above show. It is there for every title with something like it, so a title in no collection still has a row.
   - It is the nearest titles in the stored embeddings, compared with the title's own stored vector and only with vectors from the same model. **It never calls the AI**: the vectors are made nightly, and opening a page only reads them.
   - A title with no vector, or nothing near it, gets the titles sharing the most genres, best rated first.
   - Movies are matched with movies, shows with shows, and only in libraries of the same type.

Every row holds at most 20 titles (`MaxTitles`), only movies and shows, and only what the viewer can open. No row lists a title twice: a second copy (the same TMDB id, or the same name and year when either has no id, as home videos do) is listed once, another copy of the page's own title never, and a copy of a title in a collection row isn't in the similar row (`RelatedTitle.IsAnotherCopyOf`). Two films that share a name and year but have ids of their own are both listed.

## Where they show

- **`GET /api/media/{id}/related`** gives the page's rows with watch state (`LibraryItemVM`), and `collectionId` and `hasMore` on a collection's row. **See all (View all on the web) shows only when `hasMore` is true**: the collection holds more titles the viewer can open than the 20 in the row. A row that already shows everything has nothing to open. A season or episode answers with its show's. Titles are in the collection's own order; one with more than 21 starts after this title.
- **`GET /api/media/{id}/up-next`** puts the collection rows first in `relatedLists`, then *More from this Director*, then the similar row. Here a collection starts with what follows the title, in story order when the collection has one, else by release. The next film is never `nextItem`, because every client counts down to that and plays it.
  - Picking a tile there plays it, and a show has no video. So a client that opens a show's page instead says so with `includeShows=true`; without it, no show is ever sent and an episode gets no rows.
  - In the Windows and Linux app the rows show in the app window once mpv has closed (`DesktopPlaybackHost`).
  - A show or season asking which episode Play starts gets no rows: a details page waits for that answer.

**A client asks for `/related` after its page is drawn, never as part of loading it.** The rows sit last, so nothing moves when they come. A server from before them answers 404, which a client treats as no rows.
