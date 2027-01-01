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
- **The series page** opens on the run that is up next. The pills for runs show only when there are two or more, and the chosen run is kept in `?run=`. Collected editions have a row of their own, and so do the issues the library is missing (`MissingIssues`, see `book-requests.md`).
- **What "Read" opens** is decided by the server (`upNext`), never by the web app.
- **Menus** come from `useComicActions`, so a tile, a page and Home offer the same things.

- **Admins** find Fix match and Refresh details in the series' More menu. A match belongs to one run, so with two or more runs the entry names the one on show. The dialog is the one books use (`CatalogMatchModal`).
- **Credits** of the sources stand at the foot of the series and the issue page (`CatalogCredits`). The licences ask for them.

## The place

`useComicPlace` saves the page at most every 5 seconds, again after 15 seconds when a save fails, and with a keepalive request when the tab is hidden. With two pages side by side it saves the later one. When you come back to the tab and another device has read on, it asks before it moves.

A saved place is announced inside the tab (`savedPlace.ts`), because the server sends an event only when an issue is started or finished.

Starting an issue at least five into a series nobody has started asks once whether the earlier ones should be marked as read.

## Guided View

The button in the reader's bar, **G**, or View options turns it on, and `guidedSeries.ts` remembers it for the series. "Show the whole page first" is one choice for every comic. `ComicGuidedView` moves the page under a fixed screen (`cameraOn` in `guidedView.ts`) and never enlarges the picture until it is blurred. Reduced motion turns the movement off. A webtoon has no Guided View. The panels of the pages before and after are fetched ahead, and reaching the end finishes the issue even when the credits page was left out.

## Comics made of tall strips

When more than half of the pages with a known size are at least three times as tall as wide, the comic opens in Webtoon (`stripViews.ts`). Picking another view there is remembered for that series only and never changes the view of ordinary comics.

## Addresses that run out

Page addresses run out after a day. When a picture fails, `ReadComicPage` asks for new addresses, once for each page.

## The panel editor

`ComicPanelEditor` (`/edit-panels/:id`, admins only, "Edit panels" in the issue's More menu) corrects the panels of a page, as [`comics.md`](comics.md) describes.

- Each change is saved at once, one request after the other (`useSaving`). A change that a newer one replaced is skipped, and a failed one stays until Try again or Undo.
- `panelBoxes` holds the arithmetic: nothing leaves the page and no panel turns inside out.
- Undo belongs to the page and lasts while the editor is open.
