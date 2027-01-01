# Library settings for books and comics

What an admin sets per E-book, Audiobook or Comic library, and the tools for tidying one up.

## Own file name patterns

`MediaLibrary.ScannerRegex`, checked by `BookNamePatterns.ProblemWith` and tried before the built-in reading. A name the pattern doesn't read still goes through the built-in one, and details inside the file win over both.

| Library | Matched on | Needs | Can have |
| --- | --- | --- | --- |
| E-book | the path inside the library folder, without the file ending | `Title` | `Author`, `Series`, `SeriesIndex`, `Year` |
| Audiobook | the path of the book's folder inside the library folder | `Title` | the same and `Narrator` |
| Comic | the path inside the library folder, without the file ending | `Series` | `Issue`, `IssueEnd`, `Volume`, `VolumeYear`, `Year`, `Special`, `IssueTitle` |

Paths use `/` on every system. A comic with a `Volume` and no `Issue` is a collected volume. `Special` takes the words the built-in reading knows, such as `Annual` or `TPB`.

Example for `Harbor Watch/2016 no 007.cbz`:

```
^(?<Series>[^/]+)/(?<Year>\d{4}) no (?<Issue>\d+)$
```

**Check my files** (`BookFileNamesFields`, `POST /api/libraries/book-names/preview`, `BookNamePreviewer`) reads the names in the chosen folders without changing anything. It looks at 50,000 files at most and lists 150, the ones with the least in their names first. It only shows what the names say: what is inside the files is read by the scan.

## Folders two libraries read

Songs and audiobooks are both `.mp3`, so one folder can end up in two libraries. `POST /api/libraries/shared-folders` (`LibraryManager.FindSharedFoldersAsync`) names other libraries that read the same folder *and* open the same kinds of files. `SharedFoldersNotice` on the create and manage pages offers to leave the folder out of one of them.

An exclude filter that holds a slash is a **folder**, and everything in it is skipped. Any other filter is a word in a file name or the whole name of a folder, as before. `LibraryFileFilter` is the only place that decides this, for scans, the folder watcher and webhooks alike.

- Leaving a folder out (`POST /api/libraries/{id}/left-out-folders`, or the list on the manage page) removes its titles from that library right away, as taking a folder path off does. Files are never touched.
- Taking it back queues a scan.
- `CleanUpOrphanedMediaAsync` removes books, comic issues and comic series that have no files left, not only films, episodes and songs.

## Protected books

`MediaLibrary.HideProtectedBooks` (E-book libraries) hides books with copy protection from everyone who isn't a server admin. It is part of `MediaAccessRules`, so lists, search, Home and collections all follow it. The apps need to do nothing.

## Titles without an online match

`unmatched=true` on `GET /api/books` and `GET /api/comics/series` (admins only, ignored for others) lists titles that no source matched: never looked up, or looked up and not found. A comic series counts as unmatched until all of its runs have a match. The web shows it as **Show: Not matched online**, and **Fix match…** is in each title's menu.

## Changing many titles at once

**Select** on a library page (`components/Books/Selecting`) marks titles as read or unread, and lets an admin add them to a collection or edit shared details: series with numbers in order, authors, narrators, publisher, language, age rating and genres for books; publisher, age rating and reading direction for comic series.

There is no bulk endpoint. `inTurn` calls the endpoints for one title, one after the other, so each title keeps its own rules and locks. `useHeldReload` holds back the page's reloads until the end. Titles that fail stay selected and are named.
