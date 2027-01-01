# Reading history from Goodreads and StoryGraph

**Import from Goodreads or StoryGraph** (`ReadingImportPanel`, under the Plex import in Account settings) brings finished books, their dates and star ratings into the signed-in profile. The panel is there only when the profile can see a book library.

## How it runs

`POST /api/books/import/preview` and `POST /api/books/import` take the CSV file (20 MB at most) and `?replaceRatings`. Both do the same work in `ReadingImportManager`; the preview drops its changes instead of saving them, so its numbers are what the import does. The file is never stored, and the log holds counts only. There is no background job: everything is matched in memory and saved at once.

A profile imports only into itself, and only books it can open are matched.

## Reading the file

`ReadingExport` tells the two apart by a column only one of them has (`Exclusive Shelf`, `Read Status`). Columns are found by name, in any order, and a missing one is skipped. Dates may use `/` or `-`.

- **Goodreads** holds one date per book, the latest. `(Series, #2)` is taken off the title, and a rating of 0 means none.
- **StoryGraph** holds every date (`Dates Read`) and quarter stars.
- Vora rates from 0 to 10, so stars are doubled.
- 50,000 books are read at most.

## Finding the book

`ShelfMatcher` tries the ISBN (10 or 13 digits), then the title with any of the authors, then the title without its subtitle, which counts only when it leads to one work. Every edition of that work is included, because finishing one marks the others.

## What changes

- **Read:** the editions are marked as finished. Each date becomes one closed history entry, on the edition in the format the file names, unless Vora already has one within a day of it. So a second import adds nothing.
- **A book being read again** keeps its place, unless the file says it was finished after that.
- **Reading now:** the book joins Continue Reading or Continue Listening at its start, but only when Vora knows nothing about it yet.
- **Ratings** already in Vora stay, unless **Replace my ratings** is on.
- **Did not finish:** only the rating.
- **To read:** the book goes on the watchlist, in the library or not (`docs/reading-watchlist.md`), unless the profile has already started or finished it.
- Nothing is ever marked unread. Reviews are not imported.

## Tests

`ReadingExportTests` holds sample rows of both files: add one there when a file is read wrongly. `ReadingImportManagerTests` covers the rules, and `PostgresEbookTests` runs an import twice on a real database.
