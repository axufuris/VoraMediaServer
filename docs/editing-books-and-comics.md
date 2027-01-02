# Editing books and comics by hand

An admin can correct a book, a comic series or a comic issue, and can rename or merge book series, comic series and people. Online matches are a different thing: see `docs/book-and-comic-metadata.md`.

## Details

`ReadingEditEndpoints` (all `AdminOnly`), `ReadingEditManager`, `ReadingEditRepository`.

| | |
| --- | --- |
| `GET` / `PUT /api/books/{id}/edits` | `BookEdits` |
| `GET` / `PUT /api/comics/series/{id}/edits` | `ComicSeriesEdits` |
| `GET` / `PUT /api/comics/issues/{id}/edits` | `ComicIssueEdits` |

- `PUT` takes the whole set, so an app sends back everything it was given with its changes. `lockedFields` is stored as sent, limited to `EditableFields`. The web app locks a field as soon as it is changed.
- The locks are the ones scans and sources already respect. Authors, narrators and comic credits share `Cast`. A book's series and its number share `Series`.
- An edited detail is taken out of `CatalogLink.Supplied`. The source is no longer credited for it, and a later hand-picked match doesn't clear it.
- A new cover also becomes `OriginalPosterUrl`, and the old one's thumbnails are removed. Pictures are listed, uploaded and deleted through `/api/media/{id}/artwork`, like a film's.
- Typing a series name uses the author's series of that name, or the only series with that name, before it makes a new one. Moving a book to another series is done this way.

## Names

| For | Path |
| --- | --- |
| book series | `/api/books/series/{id}` |
| authors, narrators and comic creators | `/api/books/people/{id}` |
| comic series | `/api/comics/series/{id}` |

Each has `GET /names`, `POST /merge` (`mergedId`) and `DELETE /names/{nameId}`. Book series and people also have `PUT /name`; a comic series is renamed through its details. People have `POST /names` for a pen name. A name that belongs to someone else answers 409: merge the two instead.

- **The one you are on stays.** The other's titles, favorites, lists and places move to it.
- **Old names are remembered** in `BookSeriesName`, `ComicSeriesName` and `PersonName`. Scans, online sources, requests, imports and the watchlist look there first, so a rescan doesn't split them again. The original `MatchKey` or `SeriesKey` never changes.
- **Removing a name undoes a merge.** The titles' files are marked as not analyzed and their libraries are scanned, so what was filed under that name becomes separate again. Locked titles stay where they are.
- **People:** only book and comic credits move. Someone who also acts keeps their film credits. Two authors who become one also get their series of the same name merged.
- **Most merges happen by themselves**: see `docs/joining-books.md`. Removing a name also keeps the two apart from then on.
- **Comic series** merge only inside one library. Runs with the same year or volume number become one. When both have the same issue, its files become versions of one issue and each profile keeps its latest place.

`ReadingNames` holds the merging itself. It runs inside `ReferenceWriteGate`, like scans do.

## Backups

`library.reading-names` keeps the names and merges, and does the merges again on a rebuilt server. `library.media-edits` keeps locked values, including a locked series and locked credits. Scan before restoring either.

## Web

`components/Books/Editing/`: `EditReadingDetailsModal` (fields per type in `readingFields.ts`), `MergeModal`, `NamesModal`, and `useNameActions` for the menu entries. They are in the menus of a book, comic issue, comic series, book series and person.

## Tests

`PostgresReadingEditTests` (edits, merges, rescans, backups), `ReadingEditManagerTests`, `ReadingEditEndpointTests`.
