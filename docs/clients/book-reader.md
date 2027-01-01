# The ebook reader

One reader core shows ebooks on the web, in Vora Desktop, and in the Android, Fire, iPhone and iPad apps. Apple TV and
Roku have no web view, so they draw books natively. The web opens it from `ReadBookPage`
([`ebooks.md`](../ebooks.md)).

## Where things are

| Part | Place (`src/Vora.Web/`) |
| --- | --- |
| What an engine must do | `src/reader/ReaderEngine.ts` |
| The engine: Readium's ts-toolkit | `src/reader/ReadiumEngine.ts` |
| Saved place, chapters, search, read-along | `src/reader/ReaderCore.ts`, `bookMap.ts`, `chapterText.ts` |
| Themes and fonts | `src/reader/readerThemes.ts`, `readerFonts.ts` |
| The web screen | `src/components/Reader/BookReader.tsx` |
| The page the apps load | `reader.html`, `src/reader/native/`, `vite.reader.config.ts` |

Only `ReadiumEngine.ts` imports Readium. A screen that opens books loads `BookReader` with `lazyPage`, so nobody else
downloads the reader. `startLocator` and the first argument of `onProgress` are the locator as JSON text, as the server
stores it. A new `baseUrl` opens the book again at the same place, so `onRetry` can ask for a fresh address. A new
`chapter` (an href from the manifest) jumps there. `canSearch`, `readAlong` and `notes` turn on search,
read-along, and highlights, notes and bookmarks; all are off without them. `useReaderNotes` loads and saves the notes.

## What the server gives

The files are described in [`ebook-reading.md`](../ebook-reading.md). `GET /api/books/{id}/read-url` answers `{baseUrl, expiresAt}`. Under `baseUrl`: `manifest.json` (Readium web publication
manifest), `positions.json`, `content/<path>` and `narration.json` (404 without read-along). Every href is relative to
`baseUrl` and encoded the same way in all four, because they are matched as text. When a chapter does not load, the
reader reports `chapterFailed` with the place. Ask for a new address and open the book again there.

## Rules the core keeps

- **The place** is a Readium locator with the first words on the page. Opening looks for those exact words, then falls
  back to the percentage and answers `near` instead of `exact`. A changed text size, font, layout or window keeps the
  words that were at the top of the page.
- **Saving**: a turned page is saved at once, then at most every 5 seconds, and once on leaving or hiding. Opening a
  book and looking at its first page save nothing.
- **Progress** is where the page starts, and 1 on the last page of the book.
- **Read-along**: the app plays the sound and calls `speakAt(seconds)`. The core lights the sentence and turns the page.
  Turning a page by hand, with a button, a swipe or a scroll, stops following until `setFollowing(true)`. Tapping a sentence reports `spokenChosen`.
  `speakHere(savedSeconds)` says where to start: the audiobook's own place when that is on the page, or else the first
  sentence on it.
- **A book's own recording** (`narration-audio` in the manifest) can take the server a few seconds the first time, so the
  book opens without it. `opened` says `canReadAlong: false`, and `narrationReady` comes with the address of the sound once the
  sentences are known. Play that HLS address and call `speakAt` with its time. `useOwnNarration` does it on the web.
- **Nothing in a book runs**: chapters are cleaned again on arrival (`cleanChapter.ts`), and links to
  websites (`data-vora-link`, http and https only) are reported to the app, which asks before opening one.
- **Selecting text** (long press or mouse) reports `selected` with `text` (at most 4,000 characters, cut at a whole word),
  `locator` and `box`, and again whenever one of them changes. `box` is in CSS pixels from the top left of the web view:
  points on iPhone, dp on Android. Show the highlight button beside it. Save `text` as `quotedText` and `locator` as it
  is, then call `setMarks` and `clearSelection()`. `selectionCleared` comes when nothing is selected any more, or when it
  is off the screen. Turning the page clears the selection; the tap that ends one does nothing else.
- **A long press** of half a second or more is never a tap, so holding between two words does not open the controls.
- **Colours** of highlights and underlines for light and dark pages are in `src/reader/markColors.ts`. Use the same ones
  in the apps.
- **A note about a page** has no selection: save it with the place from `moved`, without `quotedText`, and leave it out of
  `setMarks`. The text in that place is the page's first words, so they would be underlined.
- **The empty margins** beside the text work like the page: taps, swipes, and scrolling in a scrolling book
  (`marginTouch.ts`). The chapter's frame only hears what happens on the text.
- At most two pages side by side, however wide the window.

## What Readium gets wrong, and where it is fixed

| Problem | Fix |
| --- | --- |
| Vertical Japanese turns a whole chapter at a time | `turn` scrolls by page |
| Similar words count as a found quote | `findQuote` checks before asking |
| A new text size loses the place | `arrange` goes back to the saved words |
| Four columns on a wide window | `columnsFor` stops at two |
| The last page of a chapter counts as 100% of it | `shownPart` measures it |
| A page that never answers leaves the book opening for ever | `arriveInTime` in `ReaderCore` starts again after 10 seconds, and gives up 30 seconds later. Time in the background doesn't count |
| Readium knows files, not the chapters inside one | `entryAt` in `ReaderCore` looks which headings the page has reached. The manifest's contents say how far into a file each one starts (`properties.progression`) |
| On a wide page a swipe must cross a third of it, so short swipes do nothing (apps only) | `REWRITES`: 100 px is enough |
| A highlight is as tall as the font claims, over the line above | `LINE_BOX` in `readerFonts.ts` |
| Blank pages, misplaced highlights and lost fonts on Android WebView 87 and older | `REWRITES` in `vite.reader.config.ts` |

The rewrites match Readium's own code, so its versions are pinned with `~`. The build fails when one no longer matches:
check on an old WebView before updating.

## Using it in an app

`npm run build:reader` writes `dist-reader/` (one script, fonts, licences). Ship the folder inside the app.

1. Load `reader.html` from an address the app answers itself (`shouldInterceptRequest` on Android,
   `WKURLSchemeHandler` on iPhone and iPad), and pass `/api/books/read/...` on that same address through to the Vora
   server. The page's policy allows only its own address, and plain `http` servers work this way.
2. Receive messages as JSON text: `VoraReaderHost.postMessage(text)` on Android (`addJavascriptInterface`),
   `webkit.messageHandlers.voraReader` on iPhone and iPad.
3. Wait for `ready`, which carries the themes and their colours for the app's own settings screen, then call
   `VoraReader.open({ baseUrl, look, place })`.

Commands and messages are typed in `src/reader/native/nativeReader.ts`. Commands return nothing; answers come as
messages. The app draws every control. On a TV the web view never takes focus: the remote's keys call `turnTowards`,
`turnChapter` and `moveSentence`. Call `savePlaceNow()` when the app goes to the background and `close()` on leaving.
Tested on Android 8 (WebView 69), Android 11 (WebView 83), WebKit 18 and Edge.

## Trying it

```
BOOKS=<folder of .epub files> npm run reader-stand-in
npx vite --port 5190
```

Open `http://localhost:5190/reader-preview.html?book=<file name>&template=cinema|aurora|light` for the web screen, or
`http://localhost:18190/reader.html` for the app page. `SERVED=<folder>` serves
books already prepared by `EbookShelf` instead: one folder per book with `manifest.json`, `positions.json` and a
`types.json` that maps each `content/` name to `<type>|<file>`. The stand-in server adds a book that tries to run scripts
(`hostile`); `/leaks` lists anything it managed to ask for. Neither page is part of the web build.
