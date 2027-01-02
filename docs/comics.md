# Comics

A Comic library (`LibraryType.Comic`) holds comics and manga. It shares reading state, history and its removal rule with [ebooks](ebooks.md). How pages come out of a file is in [`comic-files.md`](comic-files.md), and what other services know about a comic is in [`book-and-comic-metadata.md`](book-and-comic-metadata.md).

## The data

- **`ComicSeries`** is what the library page shows. Its `SeriesKey` is the title without case and punctuation, unique in the library.
- **`ComicRun`** is one numbering of a series: "Volume 2 (2020)". It isn't a `MediaItem`. Most series have one.
- **`ComicIssue`** is one issue, chapter, manga volume or collected edition (`ComicIssueKind`). Its `IssueKey` is unique in its run, and its files are `MediaPart` rows. A second file of the same issue is another version of it.
- **`ComicTopic`** is a character, team or story arc, linked to issues. An arc's link holds the issue's number in it. Without a picture of its own it shows its issues' covers, and so does a creator ([combined covers](drawn-covers.md#combined-covers)).
- Writers and artists are `Actor`s with their own `MediaCastRole` flags.

Series and issues are `MediaItem`s, so locks, artwork and the trash work as they do elsewhere.

## What a scan adds

`ComicScanManager` reads new and changed files, four at a time. `ComicIdentities` says what a file is. The people and topics of an issue are each looked up in one query (`KnownPeople`, also used for books): a server with films knows tens of thousands of actors, and asking for them one by one made a first scan six times slower.

- `ComicInfo.xml` wins over the file's path. Its `Volume` is a year from 1900 on, and a run's number below that.
- A range in a name ("Issue 012 - 014") counts only when one file could hold it: a whole number at most 100 further on. Some downloaders write the series' last number there.
- A name ending in " (1)" is a copy of the same issue, unless its pages say otherwise (below).
- **The pages have a say** (`ComicPageNames`), because downloaders often put a comic under the wrong name. When most pages are named after an annual, the file is an annual. When they name another volume of the same series, and the library has that volume (`ComicVolumesOnDisk`), the file goes there. `ComicInfo.xml` still wins.
- **Two comics with one number** (`ComicTwins`): `ComicComparer` compares a few small grey prints of the pages. The same comic becomes another version. A different one gets its own issue, named after its pages, with an `IssueKey` that holds `|~`. Catalogs are never asked about those. Files are read in rounds by copy number, so the plain name always comes first.
- A file with fewer than four pages is often a loose cover. It never opens before a whole comic with the same number.
- `GET /api/comics/misnamed-files` (admins) lists the files whose name disagrees with where they were placed.
- **The run** is found by year, then by number, then a run that has neither. A file that names no run joins the series' only run.
- Details come from the first version, and from another one when the first has no `ComicInfo.xml`. A moved file keeps its issue. When a file joins an issue that already exists, the place, favorites, lists and locked edits of the old one go along (`ComicScanRepository.FollowAsync`).
- **When the rules change**, raise the version number in `ReadingRules.Comics`. The first start with a new number keeps that moment (`ReadingRulesHistory`, in the `PluginSettings` table), and every file read before it is due, whenever the server was updated. Every comic library with such files is queued as a normal scan. Unchanged files are read two at a time and without their covers, so a slow share is hardly used.
- **Order** (`ComicOrder`): collected editions last, then by run, kind and number. In a run that has a #1, numbers below it (#0, #-1) come after the numbered issues, so the series starts at #1 and takes its cover from there. It runs over the whole series after each scan and sets `ReadingOrder` and `IsCollected`. Manga volumes are the series itself, unless the series also has single issues.
- An unreadable file is listed for the admin, as for ebooks.

Comics whose files vanish go to the Media Trash, and a series goes with its last issue. After a purge the place and history are kept under the issue's `ContentIdentity` and come back with the file.

## Who sees what

Comics stay out of every generic list (`MediaAccessRules.Visible`), as books do. Apps that can read them send `X-Vora-Capabilities: comics`. Without it the library list leaves Comic libraries out. Ratings are `ComicAgeRatings`, and a library can have a default one. A series is shown when the profile can open one of its issues, and its counts hold only those.

## Pages

`GET /api/comics/issues/{id}/pages` lists the pages with addresses good for 24 hours. They need no sign-in, because Roku can't send a header with a picture: the address is the permission, for one file of one issue.

- Three sizes: about 240 wide, about 1080 high and about 1600 wide. A double page is twice as wide in the largest one.
- `largestSide` keeps every picture within that many pixels. A page at least three times as high as wide is a strip (a webtoon) and then comes in `pieceUrls`, to draw one under the other.
- The server goes through the versions and opens the first that works. When none does, the answer is a 409 that says why.
- Resized pages are kept in `StoragePaths:ComicPages` (`ComicPageCache`), which can be emptied at any time.

## Guided View

Guided View moves from panel to panel. Each page carries a `panelsUrl`, signed like the picture's address. It answers `panels` in reading order: `left`, `top`, `width` and `height` as shares of the page, from 0 to 1. Add `rightToLeft=true` or `false` to ask for the other order.

- No panels, or no `panelsUrl`, means: show the page whole. That happens for the cover, a single picture, a strip, and a page the finder is unsure about.
- `GutterPanelFinder` follows the colour at the edge of the page between the panels, then cuts what is left along straight gutters. It tries a wider range of shades only on light paper, for old scans. The result counts only when the panels hold nearly all of the picture, hardly overlap, and have gutter along most of their sides.
- `ComicPanelOrder` sorts rows first, then columns. A double page is read one half at a time, unless a panel crosses the fold.
- `ComicPanels` finds the panels when a page is first asked for and keeps them beside the resized pages in `ComicPageCache`. **Change its `Note` when the finder changes**, or the old panels stay.
- `isCredits` marks a last page whose name doesn't follow the others (`ComicCreditsPage`). Guided View leaves it out.

### Panels set by hand

An admin corrects a page in the panel editor of the web app. Under `/api/comics/issues/{id}/versions/{versionId}/pages/{index}`, `PUT …/panels` saves the boxes and `PUT …/credits` says whether the page is a credits page. An empty list means the page is shown whole, and `panels: null` goes back to what Vora finds.

- `ComicPageEdit` belongs to the issue and to one picture: the page's name and size. So another version, or a better file under the same issue, doesn't take over boxes drawn on a different picture. Nothing a scan does touches it.
- Panels set by hand are shown in the order the admin gave them, whichever direction is asked for. They also work on covers and strips.
- They are backed up as `library.comic-pages`. Found panels aren't: they only live in the page cache.
- They go when the Media Trash is emptied of their issue.

The log category `Vora.Application.Comics.Panels` says at Debug how many panels each page has.

## The text on a page

Comic read-along speaks the lettering. A page carries a `textUrl`, signed like `panelsUrl`, once the text models are there. It answers `regions` in reading order: `kind` (`Speech`, `Caption` or `Sound`), `left`, `top`, `width` and `height` as shares of the page, `text`, and `panel`, the position of its panel in the answer of `panelsUrl` for the same direction.

- No `textUrl` means: nothing to read aloud (no models, a credits page, or a picture that can't be read). No regions means: a page without words.
- `OnnxComicLetterReader` finds the lines of lettering and reads them with two PaddleOCR models (PP-OCRv6 small, Apache-2.0, about 50 languages) on the processor, 1 to 3 seconds a page.
- `ComicTextLayout.Group` joins lines into balloons: lines of about the same size, next to each other, with no outline between them (`BalloonShape`). A coloured or squared box is a caption, and large letters outside a balloon are a sound. `InOrder` sorts them panel by panel.
- `ComicTexts` reads a page when it is first asked for and keeps the result in `ComicTextStore`, one file per comic (`<readalong>/comics/{fingerprint}.json.gz`). The name comes from the file's contents, so a renamed or moved comic keeps its text and a changed one is read again. Nothing ever makes room there; **Remove unused files** deletes the text of comics that have left. **Raise `ComicTextStore.Version` when the reading or the grouping changes.** A long strip is read in overlapping parts.
- `ComicTextModelFolder` names the three files (31 MB) in `<data>/models/comic-text`. An admin downloads them on the Read-Along page, see [read-along.md](read-along.md#files-an-admin-downloads).
- Reading aloud follows the account's read-along permission: without it there is no `textUrl`, and a page address made without it doesn't open the text.

### Reading a library ahead

`ComicTextManager` reads every page of a comic library in the background, so Read aloud starts at once. It takes one to three seconds a page, days for a big library, so `MediaLibrary.ReadComicTextAhead` is **off** until an admin turns it on (*Read comics ahead for Read aloud*). **Read now** on the library's Manage page reads it all once, whatever the switch says.

- **When it runs by itself:** the switch is turned on, a scan of the library ends, or the text models finish downloading.
- **It gives way.** Before each page it waits while anyone is playing something (`IServerActivity`) or another task runs (`ITaskQueueManager.IsDoingOtherWork`). Its task has `RunsBeside`, so it never takes one of the worker's three places, and it uses at most half the processor cores (`gently`). Somebody reading a page waits for one picture part at most.
- **It goes on after a restart** or a stop: each page is stored when it is read, and a run skips what is there. Newest comics come first.
- **`ComicTextReads`** holds one row per file: pages read of how many, and up to three failed attempts. Read now forgets the attempts. A file that isn't there at the moment is left for later. A single page that can't be drawn doesn't hold back its comic.
- **The count:** `GET /api/libraries/{id}/comic-text` (admin) answers `total`, `ready`, `couldNotBeRead`, `isRunning`, `isWaiting` and `hasFiles`; `POST` is Read now (409 without the models). `ComicTextCard` shows it where a film library shows Marker coverage.
- Its page pictures go in a cache of its own, emptied after each comic, so the pages people are reading stay in `ComicPageCache`.
- Known limits: tight hand lettering can run two words together, and two balloons that touch can become one.

## The place

`ComicReadingRules` holds the rules, `ComicReadingManager` applies them.

- The first page alone saves nothing. The last page finishes the issue.
- A finished issue is being read again only from a page in its first half, so looking something up near the end changes nothing.
- The latest reading wins. `secondsAgo` works as it does for ebooks.
- **Up next** (`upNext`): the issue that is open, else the one after the last one finished, else the first unread one. Collected editions come up only after another collected edition.
- **Continue Reading** has one entry per series: the open issue, or the next one. Home mixes it with the ebooks ([`smart-lists.md`](smart-lists.md)).
- A whole series, or everything up to an issue, can be marked as read in one call.

## Tests

`PostgresComicTests` scans real files into a real database and reads them. `ComicIdentityTests` holds the file names people use: add a line there when one is read wrongly.
