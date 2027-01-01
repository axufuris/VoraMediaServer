# Books and comics in collections

A collection can hold ebooks, audiobooks, comic series and comic issues beside films and shows, in any mix ("The Wizard of Oz": the films, the books, the comics). Everything else about collections is in [`collections.md`](collections.md) and [`theme-collections.md`](theme-collections.md).

## Who sees them

Released apps draw every collection item as a film or a show, so they must never be sent a book. Two things have to be true before an app gets one:

- It sends `reading-collections` **and** the type's own name (`ebooks`, `audiobooks`, `comics`) in `X-Vora-Capabilities`. `HttpRequest.GetCollectionAccess()` turns that into `MediaAccessFilter.CollectedReading`.
- The viewer may open the title. `MediaAccessRules.InCollections(access)` is `Visible` plus the named reading types under their own access rules. Use it for anything that lists a collection's items, never `Visible` or `Openable`.

A collection that holds only titles the app can't draw, or the viewer can't open, is left out of its lists (`CollectionSummaryVM.HasNothingForThisViewer`). An empty collection is still listed.

## What is sent

- `CollectionDetailsVM` items gain the types `Book`, `Audiobook`, `ComicSeries` and `ComicIssue`, each with the same list item its own library sends (`book`, `comicSeries`, `comicIssue`), filled by `CollectionManager.AttachReadingAsync`.
- `GET /api/collections/holding/{mediaId}` (admins) answers which collections hold a title. The Add to collection dialog ticks those.
- Smart rules are refused for the reading types. The create and edit dialogs don't offer them in a book or comic library.
- Chronology sends books and comics to the model with their kind. AI Theme reads them too: tagged and nearest titles come from the same embeddings (`FindNearestReadingAsync`), beside the 150 films and shows, so a large film library never crowds the books out.

## In the web app

- `LibraryCollections` is the **Collections** tab of the ebook, audiobook and comic libraries. The Collections page lists those libraries too.
- `CollectionDetailsPage` draws `BookTile` and `ComicTile` for reading items, so each has its own menu, place and read mark.
- `AddToCollectionProvider` (in `MainLayout`) opens the dialog from any book or comic menu. The entry exists only for admins: `useAddToCollection()` is null for anyone else.

## Tests

`PostgresReadingCollectionTests` (access, hidden collections, what an older app gets), `CollectionWriteEndpointTests`, `AddToCollectionProvider.test.tsx`, `CollectionDetailsPage.test.tsx`, `BookLibraryPage.test.tsx`.
