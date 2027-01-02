# Joining books, authors and series by themselves

The same author can be written in two ways, an ebook and its audiobook can have different titles, and a series can be split over two names. Vora joins these without an admin. Code: `Vora.Application/Books/Joining/` decides, `ReadingJoiner` carries it out.

## When

After every scan of a book library, after **Looking up details**, and once at startup (`QueueJoinBooks`). It goes over every book on the server, so books already there are covered. Each join is logged.

## Editions (`EditionJoins`)

Two books become editions of one work by the first of these that fits:

1. the same Goodreads work id,
2. the same Hardcover work id, then the same Open Library work id,
3. folder and title: one is an ebook and the other an audiobook, the first author is the same, and a title, file name or book folder of one is that of the other (`BookFolders.TitlesOf` leaves out numbers, notes in brackets and the author).

A Hardcover or Open Library id alone doesn't join two books of the same format with different titles, or with different numbers in one series, because a record can hold another book's edition by mistake.

A better id has the last word: two books with different Goodreads ids are not joined by a later step, and folder and title never join books with different ids from one source. A title that several books of one format share is not used.

**The same series and number is not enough**, because one series can be numbered in two ways (written order and story order).

Goodreads has no public API any more. Its work ids come from Chaptarr (`IReadingRequestProvider.GetBookFilesAsync`), for an admin who has it under Request Servers. `WorkIdFinder` matches its files to Vora's by file name, folder name and size, so the two may see the disk under different paths. `Book.WorkIds` keeps the ids (`gr:`, `hc:`, `ol:`); `null` is not asked yet. Chaptarr is asked only when there are books it was never asked about. Everything works without it.

Open Library files the UK and US edition of a book under one work. When a title finds nothing or only a record with fewer than 5 ratings, `OpenLibraryBookProvider` asks once more for a work with an **edition** of that title by that author.

## Authors (`AuthorJoins`)

Two people become one when their names fit ("E. R. Burrows" and "Edgar Rice Burrows", not "E. A. Burrows") **and** a source credits books of both with one author id (`CatalogLink.Authors`), or their books are in one author folder and no source gives them different ids. If a name fits two people who don't fit each other, none of them are joined. A pen name never joins by itself.

## Series (`SeriesJoins`)

The first author must be the same, and no number may hold two different books. Then either the names are equal apart from an article, a plural or a last word "series", "books" or "novels"; or one name ends with the other ("Harbor: Long Nights" and "Long Nights") and they share a book at the same number or a series folder. A name that only **begins** with the other is a series inside a bigger one and stays its own.

## What an admin did stays

- Linked or unlinked editions (`BookWorkLinkSource.Manual`) are never touched.
- Two authors or series that both have locked books are not joined. With a lock on one side, that side is kept.
- Removing a name undoes a join, and `KeptApart` remembers the pair, so it is not joined again. Merging the two by hand clears it. Backups hold it with the names.

## Books matched before these rules

`ReadingRules.Matches` says since when. A book with an older match is searched again only when it could join something (`BooksToAskAgain`): its author is written in two ways, or has an ebook and an audiobook without their other half. A title an admin locked keeps its match. Raise the version when matching changes.

## Tests

`ReadingJoinTests`, `WorkIdFinderTests`, `OpenLibraryBookProviderTests`, `PostgresReadingEditTests`.
