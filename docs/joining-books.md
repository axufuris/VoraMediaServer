# Joining books, authors and series by themselves

The same author can be written in two ways, an ebook and its audiobook can have different titles, and a series can be split over two names. Vora joins these without an admin. Code: `Vora.Application/Books/Joining/` decides, `ReadingJoiner` carries it out.

## When

After every scan of a book library, after **Looking up details**, and once at startup (`QueueJoinBooks`). It goes over every book on the server, so books already there are covered. Each join is logged.

## Editions (`EditionJoins`)

Two books become editions of one work by the first of these that fits:

1. the same Goodreads work id,
2. the same Hardcover work id, then the same Wikidata item, then the same Open Library work id,
3. folder and title: one is an ebook and the other an audiobook, the first author is the same, and a title, file name or book folder of one is that of the other (`BookFolders.TitlesOf` leaves out numbers, notes in brackets, the author, and the book's known narrators after a last ` - `, as in Chaptarr's "Title - Narrator").

A Hardcover, Wikidata or Open Library id alone doesn't join two books of the same format with different titles, or with different numbers in one series, because a record can hold another book's edition by mistake.

A better id has the last word: two books with different Goodreads ids are not joined by a later step, and folder and title never join books with different ids from one source. A title that several books of one format share is not used.

**The same series and number is not enough**, because one series can be numbered in two ways (written order and story order).

Goodreads has no public API any more. Its work ids come from Chaptarr (`IReadingRequestProvider.GetBookFilesAsync`), for an admin who has it under Request Servers. `WorkIdFinder` matches its files to Vora's by file name, folder name and size, so the two may see the disk under different paths. `Book.WorkIds` keeps the ids (`gr:`, `hc:`, `ol:`); `null` is not asked yet. Chaptarr is asked only when there are books it was never asked about. Everything works without it.

**Two titles, without Chaptarr.** Wikidata has one item for a book with all its titles, also where Open Library has two works. After the first join, `WorkFinder` asks it (`IBookWorkProvider`, plugin `wikidata_series`) about books that still lack their other half: the author has an ebook and an audiobook left, each alone. An item counts only when one of its names is the title, its author fits, it has an Open Library id, and no second item fits too (a work goes before an item for one edition). Books are then joined once more. The answer is a `CatalogLink` of its own that gives no details, so the book still counts as unmatched; "not found" is asked again after 30 days. At most 200 books are asked about in one go. Title and author are sent, with the plugin's contact.

Open Library files the UK and US edition of a book under one work. When a title finds nothing or only a record with fewer than 5 ratings, `OpenLibraryBookProvider` asks once more for a work with an **edition** of that title by that author.

## Authors (`AuthorJoins`)

Two people become one when their names fit ("E. R. Burrows" and "Edgar Rice Burrows", not "E. A. Burrows") **and** a source credits books of both with one author id (`CatalogLink.Authors`), or their books are in one author folder and no source gives them different ids. If a name fits two people who don't fit each other, none of them are joined. A pen name never joins by itself.

## Series (`SeriesJoins`)

The first author must be the same. Then one of these, and except for the first, no number may hold two different books:

- the names are the same apart from "The", "Chronicles of", and a last "Cycle", "Saga", "Chronicles", "Sequence" or "Series", and at least two books, and most of the shorter list, are in both. The numbers may differ: one source counts by publication, the other by story order;
- the names have a word in common and hold exactly the same three or more books at the same numbers, as when a source calls the audiobooks' series by a longer name than the ebooks';
- the names are equal apart from an article, a plural or a last word "series", "books" or "novels";
- one name ends with the other ("Harbor: Long Nights" and "Long Nights") and they share a book at the same number or a series folder.

A name that only **begins** with the other is a series inside a bigger one and stays its own, unless one of the first two rules fits. A word such as "Edition" or "Full-Cast" in only one of the names keeps them apart.

**One numbering.** One an admin filled is kept first. Otherwise it is the series that numbers more of the books both hold, and on a tie one that already took in another, then the one with the most numbered books. `SeriesJoins.Renumber` gives the other's books the number of the same book there; a book that isn't there keeps its own number, or has none when that number is taken. A later scan or look-up that gives a number under the other name doesn't bring the other numbering back (`BookReferences.NumberInAsync`).

## What an admin did stays

- Linked or unlinked editions (`BookWorkLinkSource.Manual`) are never touched.
- Two authors or series that both have locked books are not joined. With a lock on one side, that side is kept.
- Removing a name undoes a join, and `KeptApart` remembers the pair, so it is not joined again. Merging the two by hand clears it. Backups hold it with the names.

## Books matched before these rules

`ReadingRules.Matches` says since when. A book with an older match is searched again only when it could join something (`BooksToAskAgain`): its author is written in two ways, or has an ebook and an audiobook without their other half. A title an admin locked keeps its match. Raise the version when matching changes.

## Tests

`ReadingJoinTests`, `WorkIdFinderTests`, `WorkFinderTests`, `WikidataSeriesProviderTests`, `OpenLibraryBookProviderTests`, `PostgresReadingEditTests`.
