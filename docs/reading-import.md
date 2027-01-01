# Reading history from other services

**Import from Goodreads, StoryGraph or Calibre** (`ReadingImportPanel`, under the Plex import in Account settings) brings finished books, their dates and star ratings into the signed-in profile. The panel is there only when the profile can see a book library. **Import from another book server** (`ReadingServerImportPanel`) does the same from Audiobookshelf, Komga or Kavita, and adds comics and the place in each title. It is there once an admin has set a server's address.

## How it runs

`POST /api/books/import/preview` and `POST /api/books/import` take the CSV file (20 MB at most) and `?replaceRatings`. Both do the same work in `ReadingImportManager`; the preview drops its changes instead of saving them, so its numbers are what the import does. The file is never stored, and the log holds counts only. There is no background job: everything is matched in memory and saved at once.

A profile imports only into itself, and only books it can open are matched.

## Reading the file

`ReadingExport` tells the files apart by a column only one of them has (`Exclusive Shelf`, `Read Status`, `uuid`). Columns are found by name, in any order, and a missing one is skipped. Dates may use `/` or `-`.

- **Goodreads** holds one date per book, the latest. `(Series, #2)` is taken off the title, and a rating of 0 means none.
- **StoryGraph** holds every date (`Dates Read`) and quarter stars.
- **Calibre** (Create a catalog, as CSV) holds ratings. Calibre has no read mark of its own, so a book counts as read only when a custom Yes/No column named `#read` says so, and never has a date.
- Vora rates from 0 to 10, so stars are doubled.
- 50,000 books are read at most.

## Reading another server

`IReadingHistoryProvider` plugins (`Vora.Plugins/Providers/ReadingServers`) turn a server's answer into `ReadTitle`s. Each has one setting, the **server address**, and only an admin sets it: a person gives a key, never an address, so the import can't be used to make Vora call other machines. Redirects are not followed.

- `GET /api/books/import/servers` lists the ones that are switched on and have an address, with where to find a key.
- `POST /api/books/import/servers/{id}/preview` and `/{id}` take `{ key, replaceRatings, readAgain }`. 400 carries the reason as its detail, 404 is a server that isn't offered.
- **The key is never stored or logged.** What was read is kept in memory for 10 minutes under the profile and a hash of the key, so the import after a preview doesn't read it all again. `readAgain` skips that copy.

| Server | Key | What is read |
|---|---|---|
| Audiobookshelf | `Authorization: Bearer` | `/api/me` for progress, `/api/items/batch/get` for the titles, 50 at once. Podcasts are left out. |
| Komga | `X-API-Key` | `/api/v1/books/list`, read and in progress, 500 a page |
| Kavita | `X-API-Key` | `/api/Series/all-v2` for series with pages read, then `/api/Series/volumes` for each, 4 at once |

Kavita rates a whole series, so its rating comes over only for a book that is alone in its series. The other two have no ratings. None of their want-to-read lists come over.

## Finding the book

`ShelfMatcher` tries the ISBN (10 or 13 digits), then the title with any of the authors, then the title without its subtitle, which counts only when it leads to one work. Every edition of that work is included, because finishing one marks the others. Audiobookshelf's ASIN is tried before the ISBN.

`ReadingServerMatcher` adds what only a server knows:

1. **The same file:** same name and same size in bytes, when that leads to one title. This is what finds most titles when both servers share a folder.
2. **A comic** by its Comic Vine id, then by reading its file name the way a scan would, then by series and number. A volume without a number is found by its volume, and a number is read as a volume only when the file name says it is one. Runs with the same number are told apart by year, and two that still fit are not guessed between.
3. **A PDF** can be either, so a comic is tried first and then a book.

## What changes

- **Read:** the editions are marked as finished. Each date becomes one closed history entry, on the edition in the format the file names, unless Vora already has one within a day of it. So a second import adds nothing.
- **A book being read again** keeps its place, unless the file says it was finished after that.
- **Reading now:** the book joins Continue Reading or Continue Listening at its start, but only when Vora knows nothing about it yet. From a server it opens where the person left off: a comic on its page, an audiobook at its second when both recordings have the same length (within 2%) and at the same share when not, an e-book at the same share through the book's positions (`EbookPlaces`). A place in another format than Vora has is not carried over.
- **Ratings** already in Vora stay, unless **Replace my ratings** is on.
- **Did not finish:** only the rating.
- **To read:** the book goes on the watchlist, in the library or not (`docs/reading-watchlist.md`), unless the profile has already started or finished it.
- Nothing is ever marked unread. Reviews are not imported.

## Tests

`ReadingExportTests` holds sample rows of both files: add one there when a file is read wrongly. `ReadingImportManagerTests` covers the rules, `ReadingHistoryProviderTests` each server's answers, and `PostgresEbookTests` runs an import twice on a real database.
