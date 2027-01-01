# Comics in the web app

The pages for a Comic library. The reader itself is described in `components/ComicReader`, and the page files in [`comic-files.md`](comic-files.md).

| Address | Page |
| --- | --- |
| `/library/:id` | `ComicLibraryPage`, which `LibraryPage` opens for the type `Comic` |
| `/comic-series/:id` | `ComicSeriesPage` |
| `/comic/:id` | `ComicIssuePage` |
| `/read-comic/:id` | `ReadComicPage`, with `?version=` for a chosen file |
| `/comic-history` | `BookHistoryPage` with the format `Comic` |

Each one also works under `/server/:serverId`.

- **The library** has the tabs Series, Story arcs, Characters, Publishers and Creators. Picking one of the last four narrows the library through the address (`arc`, `topic`, `publisher`, `person`), so Back works. A story arc lists its issues in order, the others list series.
- **The series page** opens on the run that is up next. The pills for runs show only when there are two or more, and the chosen run is kept in `?run=`. Collected editions have a row of their own.
- **What "Read" opens** is decided by the server (`upNext`), never by the web app.
- **Menus** come from `useComicActions`, so a tile, a page and Home offer the same things.

- **Admins** find Fix match and Refresh details in the series' More menu. A match belongs to one run, so with two or more runs the entry names the one on show. The dialog is the one books use (`CatalogMatchModal`).
- **Credits** of the sources stand at the foot of the series and the issue page (`CatalogCredits`). The licences ask for them.

## The place

`useComicPlace` saves the page at most every 5 seconds, again after 15 seconds when a save fails, and with a keepalive request when the tab is hidden. With two pages side by side it saves the later one. When you come back to the tab and another device has read on, it asks before it moves.

A saved place is announced inside the tab (`savedPlace.ts`), because the server sends an event only when an issue is started or finished.

Starting an issue at least five into a series nobody has started asks once whether the earlier ones should be marked as read.

Page addresses run out after a day. When a picture fails, `ReadComicPage` asks for new addresses, once for each page.
