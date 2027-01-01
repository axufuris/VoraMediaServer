# Want to Read and Want to Listen

Books and comic series on the watchlist. It is the profile's existing list (`UserWatchlistItems`, `/api/watchlist`) with the types `EBook`, `Audiobook` and `Comic`, called **Want to Listen** for an audiobook and **Want to Read** for the others.

`WatchlistManager` hands everything about them to `ReadingWatchlist`, because they have no TMDB id to be known by.

## How a book is known

| Entry | `MediaItemId` | `ProviderId` / `ExternalId` |
| --- | --- | --- |
| added from the library | the book, or the comic series | both empty |
| found by a request search | none | the request app's plugin id and its id for the book or the comic's run |
| found in Discover | none | the source's plugin id and its id |
| from an import, with an ISBN | none | `isbn` and the ISBN-13 |
| from an import, without one | none | `title` and a hash of author and title (`WantedBook.KeyOf`) |

The unique index covers profile, type, provider and external id, and leaves out entries with an empty external id: a profile can want many library books that have none.

## Comics

An entry from the library is a whole series; an issue's id is read as its series. An entry from Kapowarr or Mylar3 is one run, by its Comic Vine id, with the year the run started kept as January 1st in `ReleaseDate` (`year` on the toggle and on a request). `WantedComic` decides:

- It lights up when that run has an issue on the shelf: by Comic Vine id, or by series name **and** year when either side has no Comic Vine id. An entry without a year goes by the name alone.
- Only Kapowarr's and Mylar3's ids are read as Comic Vine ids. Discover's comic ids are AniList's, and the same number there is another comic.
- Two runs of one series are two entries until they are on the shelf, where both are that series and it is shown once.
- Starting an issue that was never started takes its series off, and so does marking an issue or the series as read.
- On the calendar an issue is `isWatchlisted` when its series or run is on this profile's list.

## Rules

- **Lighting up.** An entry with no book is matched against the shelf each time the list is read (`ShelfMatcher`, `docs/reading-import.md`), so nothing has to run when a book arrives. An imported entry takes either format; one from a request takes its own. Two entries that lead to one book are shown once.
- **Requesting.** `POST /api/requests/reading` also puts the book on the list. `POST /api/watchlist/toggle` with a request app's ids also makes the request, under the same rules (`docs/book-requests.md`). An id from anywhere else, such as Discover's, only goes on the list: a request app would take it for another title. Asking for a book that an import put on the list replaces that entry, so there is one and it shows as requested.
- **Coming off.** Starting a book takes it off, and so does finishing it or marking it as read, which takes its other editions off as well. Going on with a book that was started earlier doesn't, so a book can be wanted again. Failing to take one off never fails the save.
- **The import's to-read shelf** goes on the list, except books the profile has started or finished. A second import adds nothing.
- **Access.** A library book the profile can't open isn't listed.
- **Apps.** `GET /api/watchlist` holds books and comics only for an app that sends `reading-watchlist` in `X-Vora-Capabilities`. An older app would draw them as films.

## On the web

The Watchlist page gets **E-books**, **Audiobooks** and **Comics** beside Movies & Shows once there is such an entry (`WantedBooks`). A missing book opens the request search for it when this account can request that type. The book and comic series pages have the bookmark button and their menus the same action (`useWantedBook`, `useComicSeriesMenu`).

## Tests

`ReadingImportManagerTests` covers the to-read shelf, and `PostgresEbookTests` the list itself on a real database: several books, lighting up, requesting, coming off. `PostgresComicTests` does the same for a series and its runs.

## Still to do

The Android, Roku, iPhone and Apple TV apps.
