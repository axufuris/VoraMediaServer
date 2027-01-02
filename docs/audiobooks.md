# Audiobooks

An Audiobook library (`LibraryType.Audiobook`) holds spoken books. [Ebooks](ebooks.md) share its tables, and comics ([`comics.md`](comics.md)) share the `LibraryType.HoldsBooks()` rules, reading state and history.

## The data

- `Book : MediaItem` is one edition of one title (an audiobook today). Files are ordinary `MediaPart` rows; one of a book's parts may be one of many MP3 files, and all of them together are one timeline.
- `BookSeries` and `SeriesPosition` (a decimal, so 2.5 works). Authors and narrators are `Actor` rows with a book role, so a person who narrates a book and plays in a film is one person.
- `UserReadingState` (place, finished, times finished, speed), `ReadingHistory` (one row per listening run) and `BookBookmark`, all per profile. `UserMediaState` is never used for books.
- `BookNames.WorkKey` (title plus first author) ties the editions of one work together. Finishing one edition marks the others finished, unless the profile turned that off (`docs/reading-up-next.md`).
- **One person, one series, one work.** `A.B. Lane`, `A. B. Lane` and `a.b. lane` are one person (`KnownPeople`); a full first name is not merged, an admin does that. A series and a work are shared when the name is the same and the first authors can be the same person, initials included (`BookReferences`). `(… Edition)` in a title doesn't make another work. Two books matched to the same record of a source join one work (`BookWorkLinkSource.Provider`), unless an admin linked them. Editions of a work share the series when one of them lacks it, but only a series with someone behind it: the edition's own file (`Book.IsSeriesFromFile`), an online source or a lock.

## What a scan adds

`AudiobookScanManager` lists the folders, groups files into books, and reads only the ones that changed.

- **Grouping** (`AudiobookFolders`). A folder is a book, with `CD 1`, `Disc 2` and `Part 3` folders folded into it. A folder whose files carry different names, and every file at the top of the library, is split by name instead. An `.m4b` beside a folder of MP3s is a version of its own. Files sort the way people count (`NaturalNameComparer`).
- **Names** (`AudiobookIdentities`). Tags win when they hold a real title; `Track 01`, `Chapter 3` and a title cut short do not. The folder layout fills the rest: `Author/Title`, `Author/Series/3 - Title`, `Author/2019 - Title {Narrator}`, `Author/Title - Narrator`, `Author/Title (2019)` and the like (`LocalAudiobookPatterns`). A library can have its own pattern, tried first, which needs a `Title` group.
- **Tags** written by iTunes, tone and Libation are read. A comment is used as the description only when it is at least 60 characters long. When nothing else names the series, a file called `Author - Series 18 - Title` does. What is said in `docs/ebooks.md` about titles and about rules that change holds here too.
- **A series needs someone behind it.** When a file is read and no longer names a series, the book loses it, unless an online source gave it or an admin locked it; then another edition may share its own. The online sources are asked again after that (`CatalogTimes.AskNow`), because they don't replace a series a file gave.
- **Chapters** (`AudiobookTimeline`) come from the file's own chapters, then a `.cue` file, then one per file.
- **Cover** is the picture inside the file. A book without one gets [a cover Vora draws](drawn-covers.md).
- Details from online sources are filled in after the scan by `BookDetailsManager` ([`book-and-comic-metadata.md`](book-and-comic-metadata.md)), not by the film and show lookup, which `LooksUpMetadataOnline` keeps away from books.

Books whose files vanish go to the Media Trash like videos. A purge keeps reading places, history and bookmarks in `PreservedUserMediaData.ReadingJson`, and a book that returns gets them back.

## Who sees what

- `MediaAccessRules.Openable` decides whether a profile can open a title, books included. `MediaAccessRules.Visible` is `Openable` without books. Every generic list (Home rows, search, collections, recently added) uses `Visible`, because apps released before books cannot draw one. **A new list that should hold books must ask for `Openable` on purpose.**
- Apps that know books send `X-Vora-Capabilities: audiobooks` (`ClientCapabilities`). Without it the library list leaves audiobook libraries out and Continue Listening leaves audiobooks out. A missing header and an empty one mean the same. SignalR requests may not carry it. `reading-calendar` in the same header asks for books and comics on the release calendar.
- Age ratings use one scale, `BookAgeRatings.All`. A profile with any rating limit never sees an unrated book, unless the library has a `DefaultAgeRating`. A rating limit with no book ratings picked puts no limit on rated books.

## Search

`GET /api/search` answers `books`, `audiobooks`, `comics` and `bookPeople` beside the other lists, each only for an app whose `X-Vora-Capabilities` names the type (`ReadingSearchViewer`), under the same access rules as the library.

- **Books** (`BookRepository.SearchAsync`): every word in the title, series, author or narrator; titles that start with the words first. `BookSearchTerms` reads a number at the end (`Tideline 2.5`, `Tideline, book #2`) as the place in a series too, and puts that book first; a library's own search box does the same. An ISBN or ASIN answers only that book.
- **Comics** (`ComicRepository.SearchAsync`): `ComicSearchTerms` reads `Saga #12` or `Saga vol. 3` and puts that issue first, then series, then issues by their story's title.
- **People** (`SearchRepository.SearchBookPeopleAsync`): authors, narrators and comic creators with their roles (`BookCrafts`) and the library that holds most of their titles, which is the page a person opens. They are left out of `actors`.

## Listening

`GET /api/books/{id}/stream-url` answers a signed address that needs no sign-in, for 24 hours.

- **File**: one AAC `.m4b` / `.m4a` / `.mp4`, served with ranges.
- **Hls**: everything else, MP3 included, and any request with `quality` or `speed`. `AudiobookStreaming.Playlist` writes the complete playlist at once from the book's length, in segments of 2.56 seconds (120 AAC frames at 48 kHz, so segments meet without a gap; short, because a Roku can only jump to the start of one). `FFmpegAudiobookSegments` starts FFmpeg at the segment asked for and lets it run on; a request more than 6 segments past what that run has made starts a new one there, because FFmpeg makes about 8 seconds of audio a second and waiting for it would take longer. The list FFmpeg gets opens the first file a second before the place (`inpoint`), and `CutTo` drops that second by its timestamps: with `-ss` its concat reader would read everything before the place. Two people can be at different places of one stream, so every place someone waits for has a run, four at most; a further request waits its turn. A run nobody waits for is stopped when another is needed, so quick jumps don't pile up, and otherwise after two minutes without a request. Each run writes to a folder of its own inside `book_<fingerprint>` in the audio cache of the transcode folder, and those are swept after six hours.
- `speed` (0.5 to 3.5) is for players that cannot change speed themselves. The playlist is then `length / speed` long. **Places are always saved in book time.**

`ListeningRules` holds the rules: a book never started is not saved before 30 seconds; it is finished in its last 30 seconds or once its closing credits chapter begins; starting again after that opens a new history row. `ReadingManager` sends `ReadingStateChanged` to the profile's other devices.

### Going back a little after a break

A listener who comes back after a break hears the last words again. **Every player follows this table**, in the web app `rewindAfterPause` (`utils/bookProgress.ts`):

| Away for | Goes back |
| --- | --- |
| under 10 seconds | 0 |
| under 5 minutes | 3 seconds |
| under 1 hour | 10 seconds |
| under 24 hours | 20 seconds |
| 24 hours or more | 30 seconds |

- In book time, whatever the speed, and never past the start of the chapter.
- It applies to Play after a pause (away since the pause) and to opening a book at its saved place (away since `lastListenedAt`).
- It does not apply to a place the listener chose: a chapter, a bookmark, a sentence, the seek bar or a skip, also when chosen during the pause. Nor to a finished book, which starts at 0.
- **Rewind after a pause** switches it off, per device, on by default.
- A save that doesn't move the place (`ListeningRules.IsStillThere`, half a second) keeps `lastListenedAt`. A player that stays paused all night and saves again when it closes would otherwise say the listener was just there.

History can be removed by any profile without a rating limit, the same rule as viewing history. The server decides and says so in `canRemove`.

## In the web app

- `LibraryPage` opens `BookLibraryPage` for an Audiobook library (tabs Books, Series, Authors, Narrators). The tab, series and person are in the address, so Back works. `BookPage` is `/book/:id`, `BookHistoryPage` is `/listening-history` (and `/reading-history` for e-books); both also live under `/server/:serverId`.
- A book is played by `AudiobookPlayer` (`playbackContextType` `Audiobook`), not by the music player. `useAudiobookPlayback` opens the book, asks for a stream address, and saves the place every 15 seconds and on pause, seek, a new chapter, the end and leaving the page. When a stream breaks it asks once for a new address and goes on from the same place.
- The seek bar is the current chapter. The time left in the whole book is under it.
- **Going back a little after a pause** (`resumeAfterPause`): see above. It can be switched off in the player's Audio panel, beside quality, skip silence and boost voices. These are per device; speed is per book and follows the listener.
- `useBookActions` holds what a book's menu, page and Home tile can do. Add an action there.
- Smart lists have sources of their own for books and comics ([`smart-lists.md`](smart-lists.md)).

## Tests

`PostgresAudiobookTests` runs the queries on a real database. `AudiobookSegmentFileTests` proves with real FFmpeg that segments made out of order join into the original length and that speed keeps the pitch; it is skipped where FFmpeg is missing.
