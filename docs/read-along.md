# Read-along

Read-along plays an audiobook while the e-book lights up the sentence being read. `src/Vora.Application/Books/ReadAlong` works out when each sentence of an e-book is spoken in an audiobook. The matching takes file paths, like [`ebook-reading.md`](ebook-reading.md), and knows nothing about libraries or accounts. `ReadAlongManager` ties it to both.

A book with narration of its own (EPUB media overlays) needs none of this. Its times come from `Ebook.Narration`.

## On the server

**It is off until an admin turns it on** under Admin, Read-Along (`ServerSettings.EnableReadAlong`), because it keeps the processor busy. Each book library can also be left out (`MediaLibrary.EnableReadAlong`), and both the e-book's and the audiobook's have to allow it. Turning it off stops a book that is being made at the next part. What is ready stays ready.

- **Which books:** an e-book and an audiobook of the same `BookWork`. The scan links them by title and author. An admin links or unlinks by hand from a book's menu (`EditionManager`), and a scan never changes that (`BookWorkLinkSource.Manual`). Protected e-books are left out, and abridged audiobooks are only made when an admin asks.
- **When:** `QueueMissingAsync` runs after every scan of a book library and when a switch is turned on. It queues one *Read-Along Analysis* task for each pair without timings, one at a time (resource key `read-along`).
- **Giving way:** before each ten-minute part it waits while a stream or Live TV is playing. It doesn't hold back an automatic update, because it goes on where it was after a restart.
- **On a worker:** with transcode workers on (`Workers__Dispatch`), a part goes to a worker that offers to listen, and the server listens itself when none is free or one fails. See [`distributed-transcoding.md`](distributed-transcoding.md#listening-to-audiobooks).
- **What is stored:** `ReadAlongAsset` keeps the outcome of a pair (`Ready`, `NoMatch`, `Failed`), the coverage and the fingerprints. Waiting and progress are read from the task queue. A pair is made again when the size of a file changes.
- **Failures** are tried three times, then left until an admin presses Try again. A model that can't be downloaded doesn't count, and raises an admin notification.
- **Low matches:** under 25 % it is a `NoMatch` and never offered. Under 80 % it is offered with a warning.

| Address | |
| --- | --- |
| `GET /api/books/{id}` | `otherEditions[].readAlong` says how each pair stands. Viewers only see pairs that are ready or on their way. |
| `GET /api/books/{id}/read-url?audiobookId=` | A `baseUrl` whose pages and `document/` carry the sentence ids, with `narration.json`. 409 until it is ready. |
| `GET /api/books/{id}/place-from/{otherId}` | Where this edition goes on from the other one's place: `positionSeconds` or `locator`. `isExact` is false when it was carried over by percentage. Nothing is saved. |
| `POST /api/books/{ebookId}/read-along/{audiobookId}` | Admin: make it now. |
| `POST` and `DELETE /api/books/{id}/link` | Admin: link to `{otherBookId}`, or take it out of its group. |
| `GET` and `PUT /api/read-along`, `POST /api/read-along/retry`, `DELETE /api/read-along/models/{id}` | Admin: the Read-Along page. |
| `POST /api/libraries/{id}/read-along-files/remove` | Admin: delete the files saved beside the books. |

**Folders:** `StoragePaths:ReadAlong` (`<data>/readalong`) holds the words and the maps, and `StoragePaths:Models` (`<data>/models`) the speech models. Both show on the Storage page. Remove Unused Files deletes timings no pair uses, never a model. A library with `SaveReadAlongBesideBooks` also gets the file described under *Beside the book*.

## What to call

`IReadAlongMaker.MakeAsync(request, progress, token)` returns a `ReadAlongMap`.

| `ReadAlongRequest` | Meaning |
| --- | --- |
| `BookPath` | The EPUB, MOBI or AZW3 file. |
| `Audio` | The audiobook's files in playing order with their measured lengths, the same list the stream is made from. |
| `ConvertedFolder` | The one `IEbookShelf` uses. |
| `ReadAlongFolder` | Where the words and the maps are kept. |
| `ModelsFolder` | Where the speech models are kept. |
| `Model` | An id from `SpeechModels`. Empty means the default. |
| `BeforeListening` | Awaited before each part, so the caller can pause or stop. |

It is safe to call again at any time:

- A map that fits the two books is returned at once.
- The audio is listened to in parts of ten minutes, and the words of each part are kept. After a stop or a restart only the missing parts are done.
- When the e-book file changes, or `ReadAlongMap.CurrentVersion` does, the kept words are matched again without listening. That takes seconds.

One book at a time is enough: whisper.cpp uses half the processor, eight threads at most, at a lower priority. It can be a `SpeechReaderException` (no whisper.cpp, or it failed), a `ModelFileException` (no model; its message says how to copy one by hand) or a `BookFileException`.

`IReadAlongStore.Find(bookPath, BookFingerprint.Of(bookPath), BookFingerprint.Of(audio), folder)` only looks for a map.

## Showing it

- `narration.json` is `map.Pages`. It has the same shape as a book's own narration, and its times are on the audiobook's own timeline.
- **The pages must come from `Ebook.ReadWithSentences`** instead of `Read` while read-along is on. It is the same cleaned page with every sentence in a `<span id="vora-s12">`, which is what the times point to. For the TVs, `Ebook.ReadDocumentWithSentences` gives the [reading document](reading-documents.md) whose `anchors` include the same ids. Serve it with a different address or cache tag from the plain page.
- `TimeOf(href, fragment)` and `SentenceAt(seconds)` go between a place in the text and one in the audio, so someone can read on where they stopped listening.
- `TextCovered` is the share of the book's words that were heard. Under 80 % (`MayBeAnotherEdition`) the audiobook is probably abridged or a different edition, and the person should be told.

- **In the web reader**, *Read along* starts it. `useReadAlong` follows the audiobook in the player; `useOwnNarration` plays a book's [own recording](ebook-reading.md#a-books-own-narration). Turning a page yourself stops the page from following, until *Follow*.

## How the times are found

1. **Sentences** (`SentenceMarker`, and the `SentenceSplitter` reading documents use): each page is split into sentences, numbered from the top. Note marks, hidden text and contents lists aren't read aloud, so they get none. A sentence longer than 220 characters is split at a pause.
2. **Words** (`WhisperSpeechReader`): ffmpeg makes a 16 kHz mono file of each part, and whisper.cpp (`SpeechTool`, here or on a worker) writes down the words with their times. Those come out about 0.15 seconds late, which is taken off. Parts overlap by ten seconds so no word is cut in two.
3. **Matching** (`WordMatcher`): both sides are reduced to plain words (`SpokenText`: case, accents, apostrophes, short forms and small numbers). Phrases that occur once on both sides tie the two together, in order, and the words between them are then matched one by one, with room for misheard ones.
4. **Times** (`SentenceTimer`): a sentence gets its first and last matched word. One that was misheard as a whole gets its share of the gap between its neighbours. Text that isn't in the audio, and audio that isn't in the text, such as a publisher's introduction, is left out.

**The numbering must stay the same for the same file.** Raise `SentenceMarker.Version` when a change to it or to `SentenceSplitter` moves it.

## Beside the book

`SaveBeside(bookPath, map)` writes `Title.vora-readalong.json.gz` next to the e-book, one file for all its narrations, and `RemoveBeside` deletes it. `Find` looks there too, so the times survive a new server or a moved library. Books are known by size and content (`BookFingerprint`), not by name or date. A file that doesn't fit or makes no sense is ignored.

## Files an admin downloads

`ModelPacks` (`Vora.Application/ModelFiles`) looks after files that are too big to ship and that nobody should wait for while reading: `comic-text` (31 MB, reads speech balloons) and `voices` (330 MB, Vora's voices). The admin page shows the size before anything is downloaded.

| Endpoint (admin) | |
|---|---|
| `GET /api/read-along/packs` | `isReady`, `hasFiles`, `progress` (0 to 1 while downloading, else null), `error`, the folder and the files |
| `POST /api/read-along/packs/{id}/download` | 202. One pack at a time, in the background, and asking twice is harmless. A restart stops it; the next Download goes on where it was. |
| `DELETE /api/read-along/packs/{id}` | 204, or 409 while it is being downloaded |

`ModelFileStore` does the downloading for packs and speech models alike. A new pack is a `ModelPack` with a pinned address per file (a revision, never `main`), its name in `ModelPackCards.tsx`, and a line in `adminSearch.ts`.

## whisper.cpp and its models

- The program is pinned by version and SHA-256 in `src/Vora.Api/Dockerfile` (the `speech` stage both images start from, amd64 and arm64) and `installer/windows/dependencies.json`. It runs on the processor only. **Raise both together.**
- Models aren't shipped. `ModelFileStore` downloads the chosen one the first time it is needed, goes on after a broken download and checks the SHA-256. All are multilingual.

| Id | Download | Speed |
| --- | --- | --- |
| `base` (default) | 60 MB | about 10 times as fast as the audio on 4 threads, 20 times on 8 |
| `small` | 190 MB | about 6 times on 8 threads |
| `large-v3-turbo` | 574 MB | about as fast as the audio on 4 threads |

Accuracy matters less than for subtitles, because the words themselves come from the book. On a public domain recording of *Alice in Wonderland* (3 h 10 min) the default model timed all but 5 of the sentences in its chapters, half of them within 0.06 seconds of where the reader starts the sentence and 98 % within one second.
