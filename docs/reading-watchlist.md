# Want to Read and Want to Listen

Books on the watchlist. It is the profile's existing list (`UserWatchlistItems`, `/api/watchlist`) with the types `EBook` and `Audiobook`, called **Want to Read** for an e-book and **Want to Listen** for an audiobook. Comics aren't on it yet.

`WatchlistManager` hands everything about a book to `ReadingWatchlist`, because books have no TMDB id to be known by.

## How a book is known

| Entry | `MediaItemId` | `ProviderId` / `ExternalId` |
| --- | --- | --- |
| added from the library | the book | both empty |
| found by a request search | none | the request app's plugin id and its id for the book |
| from an import, with an ISBN | none | `isbn` and the ISBN-13 |
| from an import, without one | none | `title` and a hash of author and title (`WantedBook.KeyOf`) |

The unique index covers profile, type, provider and external id, and leaves out entries with an empty external id: a profile can want many library books that have none.

## Rules

- **Lighting up.** An entry with no book is matched against the shelf each time the list is read (`ShelfMatcher`, `docs/reading-import.md`), so nothing has to run when a book arrives. An imported entry takes either format; one from a request takes its own. Two entries that lead to one book are shown once.
- **Requesting.** `POST /api/requests/reading` also puts the book on the list. `POST /api/watchlist/toggle` with a request app's ids also makes the request, under the same rules (`docs/book-requests.md`). Asking for a book that an import put on the list replaces that entry, so there is one and it shows as requested.
- **Coming off.** Starting a book takes it off, and so does finishing it or marking it as read, which takes its other editions off as well. Going on with a book that was started earlier doesn't, so a book can be wanted again. Failing to take one off never fails the save.
- **The import's to-read shelf** goes on the list, except books the profile has started or finished. A second import adds nothing.
- **Access.** A library book the profile can't open isn't listed.
- **Apps.** `GET /api/watchlist` holds books only for an app that sends `reading-watchlist` in `X-Vora-Capabilities`. An older app would draw them as films.

## On the web

The Watchlist page gets **E-books** and **Audiobooks** beside Movies & Shows once there is such an entry (`WantedBooks`). A missing book opens the request search for it when this account can request that type. The book page has the bookmark button and a book's menu the same action (`useWantedBook`).

## Tests

`ReadingImportManagerTests` covers the to-read shelf, and `PostgresEbookTests` the list itself on a real database: several books, lighting up, requesting, coming off.

## Still to do

Comic series, once comics are on `main`. The Android, Roku, iPhone and Apple TV apps.
