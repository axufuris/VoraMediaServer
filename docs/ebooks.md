# Ebooks

An Ebook library (`LibraryType.EBook`) holds books to read. It shares its tables, access rules, history and work matching with [audiobooks](audiobooks.md). This page covers what is different. How a file becomes pages is in [`ebook-reading.md`](ebook-reading.md), what Vora can take from a file is in [`book-files.md`](book-files.md), and the reader is in [`clients/book-reader.md`](clients/book-reader.md).

## The data

- One `Book` with `BookFormat.EBook` is one title. Its EPUB, AZW3, MOBI and PDF files are `MediaPart` rows, and `PartNumber` is the order Vora prefers them in: EPUB, AZW3, MOBI, PDF, then protected files in the same order.
- `Book.IsProtected` is true when the preferred file is protected, so every file is.
- `UserReadingState.Locator` is the place, a Readium locator kept as JSON text. `Progress` is 0 to 1. `DeviceName` is the device that saved it last.
- `BookAnnotation` is a bookmark, highlight or note, for one profile.
- `UnreadableLibraryFile` is a file a scan could not take in, with the reason.

## What a scan adds

`EbookScanManager` lists the files and reads only new and changed ones, four at a time. EPUB files go first, so the other formats of a title find their book already there.

- **Each book is saved in one transaction** (`BookScanRepository`, comics too): a save waits for the disk once instead of three or four times, and a book that fails leaves no work, series or author behind.
- **A new file joins a book** when the work and language match and either every file of that book is gone (it was moved), or the book has files in the same folder and none of this format.
- **Names** (`EbookReader`, `EbookIdentities`). Calibre's `metadata.opf` beside the file wins, then the file's own details, then its path. In a folder with several books, `metadata.opf` counts only for the book whose title it names. A title a program left behind (`Microsoft Word - draft.doc`, `Unknown`) is not used. A one-word title that matches the file name is used unless it looks like a file name (`tpl_v2`, `lighthouse`).
- **Paths** (`LocalEbookPatterns`): `Author/Title (12)/file`, `Author/Series/02 - Title`, `Author/Title`, `Author - Title`, `Author - [Series 03] - Title` and the like. A library's own pattern is tried first and needs a `Title` or `FileTitle` group.
- **Titles that carry more than the title.** `Title (Series 04)`, `Series #4: Title`, `[Series, Book 4] Title`, `Series 04 - Title` and `Author - Series 04` are taken apart, and a number in the file name wins over one inside the file. `Title: A Series Novel` gives a subtitle. A creator that is really the title is dropped. Labels such as "SUMMARY:" before a description are left out (`BookText`).
- **When the rules change**, raise the version number in `ReadingRules.Books` (audiobooks too). The first start with a new number keeps that moment (`ReadingRulesHistory`, in the `PluginSettings` table). Every library with a file read before it is queued as an ordinary scan, which reads those files once more, two at a time. Matches already stored are not asked about again; **Refresh Metadata** reads the files and then asks about everything.
- **Details come from the preferred file only**, so a MOBI with poor details does not overwrite the EPUB's.
- **Cover**: the picture inside the file, then `cover.jpg` or `folder.jpg` in a folder that holds only this book. Covers are saved by content as `book_cover_<hash>` with the custom artwork. A book without one gets [a cover Vora draws](drawn-covers.md).
- **A file that can't be read** is listed for the admin (`GET /api/books/unreadable-files`) and left alone until its size or date changes.
- **A PDF is a file of a book like the others**, ranked after MOBI. Its details are believed only when they agree with the file name (`PdfDetails`), because a PDF's title is often the name of a draft and its author a user name. Its cover is its first page.

Books whose files vanish go to the Media Trash, as audiobooks do.

## Who sees what

Apps that can open ebooks send `X-Vora-Capabilities: ebooks`. Without it the library list leaves Ebook libraries out and Home leaves Continue Reading out. The app that gets a reader adds the name.

## Opening a book

`GET /api/books/{id}/read-url` answers `{baseUrl, expiresAt}`, good for 24 hours and for one file of one book.

- `EbookOpener` tries the files in order and answers the first that opens. When none does, the answer is a 409 whose `detail` says why: the file is missing, protected or damaged.
- The routes under `baseUrl` need no sign-in, because a web view and a book's own pictures can't send a header. The address is the permission. They answer with a content security policy that runs nothing and loads nothing from elsewhere.
- `content/` holds the pages for a web view, `document/` and `picture/` the same book for the TVs ([`reading-documents.md`](reading-documents.md)).
- Kindle files are turned into EPUB the first time and kept in `StoragePaths:ConvertedBooks`. The folder can be emptied at any time. **Remove Unused Files** deletes the copies of books that have left the library ([`unused-files.md`](unused-files.md)).

### PDF

A PDF's pages are pictures, so it is read as pages and never as text. `opensAsPages` on a book says its best file is a PDF; `read-url` answers 409 for such a book. `GET /api/books/{id}/pages?largestSide=` (`BookPageManager`) answers `{bookId, fileId, startPage, expiresAt, pages, contents}`. Each page has `smallUrl`, `mediumUrl`, `largeUrl` and `zoomUrl` (up to 3200 wide), drawn and cached by the comic reader (`docs/comic-files.md`). `contents` is the PDF's outline, entries without a page left out. `largestSide` keeps every picture within what a screen can draw.

The place is an ordinary locator, `{"href":"book.pdf","type":"application/pdf","title":"Page 12","locations":{"position":12,"totalProgression":0.5}}` (`BookPagePlaces`); progress is the page's index over the last page's. A place saved in another file of the book opens at the page its progress falls on. There is no search, text selection, read-along or reading aloud.

## Read-along

An e-book and an audiobook of the same book can be read together: [`read-along.md`](read-along.md).

## The place

`POST /api/books/{id}/progress` takes `{locator, progress, secondsAgo}`. `EbookRules` holds the numbers.

- **The latest reading wins**, even when it is further back. An app that was offline sends `secondsAgo`, and a save older than the one stored changes nothing. The answer is always the stored state, so the app can offer to go there.
- Opening a book and looking at its first page saves nothing (`PeekBefore`).
- A book is finished at 97% (`FinishedFrom`), because few people turn the pages after the last chapter. Opening a finished book keeps it finished until the reader is past 2% (`ReadingAgainFrom`).
- A locator is at most 8,000 characters and has to be a JSON object.

`POST /api/books/series/{id}/finished` (`finished`, `format`, `throughBookId`) marks a whole series, or the books up to and including one, for ebooks and audiobooks alike. Books that already carry the mark are left as they were, and only one `ReadingStateChanged` is sent.

Books, comic issues and comic series take star ratings through the same `PUT /api/media/{id}/rating` as films; their details carry `myRating` and `serverAdminRating`, and the web draws them with `HeroRate` and `ViewerRatings`.

`ReadingStateChanged` tells the profile's other devices when a book is started, finished or started again, not at every page.

**Continue Reading** is a row of its own on Home (`SmartListSource.ContinueReading`), also at `GET /api/books/continue-reading`. Audiobooks stay in Continue Listening.

A book brought in as being read by an [import](reading-import.md) has a start date and no place. It is in Continue Reading and opens at the beginning.

## Bookmarks, highlights and notes

`AnnotationManager`, under `/api/books/{id}/annotations`. A highlight needs its text (4,000 characters at most) and is yellow unless a colour is picked: yellow, green, blue, pink or purple. Colours are names, and each app draws them from its theme. A profile only ever reaches its own.

`GET /api/books/{id}/annotations/markdown` answers them as one Markdown file, in the order of the book and under its chapters (`AnnotationMarkdown`). The chapter is the locator's `title`, so an app that saves one without it puts it under "Other pages".

## In the web app

- The library, book and history pages are the audiobook ones, told apart by the book's `format`: 2:3 covers (`coverShape`), no lengths or narrators, and the reading words of `startLabel`. An admin sees the files that couldn't be read above the books (`UnreadableFiles`).
- `ReadBookPage` is `/read/:id`, also under `/server/:serverId`. It asks for the book and a fresh address each time, opens [`BookReader`](clients/book-reader.md) at the saved place (a finished book at its start), and asks for a new address when a page fails, at most twice in a row. The address is never stored.
- `useReadingPlace` saves the place. A save that fails is tried again every 15 seconds with `secondsAgo`, so a later place from another device wins. When the page comes back to the front it reads the state before saving, and asks whether to go to a place another device has reached in another chapter.
- A Continue Reading tile (`ContinueReadingTile`) opens the reader straight away.

A PDF opens in the comic reader instead (`PageBookReader` over `ComicReader` with `kind="book"`), with its contents, bookmarks and notes on pages. Past 1600 pixels wide a page is drawn again from `zoomUrl`.

## Tests

`PostgresEbookTests` scans real files into a real database and saves places. `EbookPathNamesTests` holds the file names people use: add a line there when one is read wrongly.
