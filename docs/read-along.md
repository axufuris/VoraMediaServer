# Read-along

Read-along plays an audiobook while the e-book lights up the sentence being read. `src/Vora.Application/Books/ReadAlong` works out when each sentence of an e-book is spoken in an audiobook. Like [`ebook-reading.md`](ebook-reading.md), it takes file paths and knows nothing about libraries or accounts.

A book with narration of its own (EPUB media overlays) needs none of this. Its times come from `Ebook.Narration`.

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

It is safe to call again at any time:

- A map that fits the two books is returned at once.
- The audio is listened to in parts of ten minutes, and the words of each part are kept. After a stop or a restart only the missing parts are done.
- When the e-book file changes, or `ReadAlongMap.CurrentVersion` does, the kept words are matched again without listening. That takes seconds.

One book at a time is enough: whisper.cpp uses half the processor, eight threads at most, at a lower priority. It can be a `SpeechReaderException` (no whisper.cpp, or it failed), a `SpeechModelException` (no model; its message says how to copy one by hand) or a `BookFileException`.

`IReadAlongStore.Find(bookPath, BookFingerprint.Of(bookPath), BookFingerprint.Of(audio), folder)` only looks for a map.

## Showing it

- `narration.json` is `map.Pages`. It has the same shape as a book's own narration, and its times are on the audiobook's own timeline.
- **The pages must come from `Ebook.ReadWithSentences`** instead of `Read` while read-along is on. It is the same cleaned page with every sentence in a `<span id="vora-s12">`, which is what the times point to. For the TVs, `Ebook.ReadDocumentWithSentences` gives the [reading document](reading-documents.md) whose `anchors` include the same ids. Serve it with a different address or cache tag from the plain page.
- `TimeOf(href, fragment)` and `SentenceAt(seconds)` go between a place in the text and one in the audio, so someone can read on where they stopped listening.
- `TextCovered` is the share of the book's words that were heard. Under 80 % (`MayBeAnotherEdition`) the audiobook is probably abridged or a different edition, and the person should be told.

## How the times are found

1. **Sentences** (`SentenceMarker`, and the `SentenceSplitter` reading documents use): each page is split into sentences, numbered from the top. Note marks, hidden text and contents lists aren't read aloud, so they get none. A sentence longer than 220 characters is split at a pause.
2. **Words** (`WhisperSpeechReader`): ffmpeg makes a 16 kHz mono file of each part, and whisper.cpp writes down the words with their times. Those come out about 0.15 seconds late, which is taken off. Parts overlap by ten seconds so no word is cut in two.
3. **Matching** (`WordMatcher`): both sides are reduced to plain words (`SpokenText`: case, accents, apostrophes, short forms and small numbers). Phrases that occur once on both sides tie the two together, in order, and the words between them are then matched one by one, with room for misheard ones.
4. **Times** (`SentenceTimer`): a sentence gets its first and last matched word. One that was misheard as a whole gets its share of the gap between its neighbours. Text that isn't in the audio, and audio that isn't in the text, such as a publisher's introduction, is left out.

**The numbering must stay the same for the same file.** Raise `SentenceMarker.Version` when a change to it or to `SentenceSplitter` moves it.

## Beside the book

`SaveBeside(bookPath, map)` writes `Title.vora-readalong.json.gz` next to the e-book, one file for all its narrations, and `RemoveBeside` deletes it. `Find` looks there too, so the times survive a new server or a moved library. Books are known by size and content (`BookFingerprint`), not by name or date. A file that doesn't fit or makes no sense is ignored.

## whisper.cpp and its models

- The program is pinned by version and SHA-256 in `src/Vora.Api/Dockerfile` (amd64 and arm64) and `installer/windows/dependencies.json`. It runs on the processor only. **Raise both together.**
- Models aren't shipped. `SpeechModelStore` downloads the chosen one the first time it is needed, goes on after a broken download and checks the SHA-256. All are multilingual.

| Id | Download | Speed |
| --- | --- | --- |
| `base` (default) | 60 MB | about 10 times as fast as the audio on 4 threads, 20 times on 8 |
| `small` | 190 MB | about 6 times on 8 threads |
| `large-v3-turbo` | 574 MB | about as fast as the audio on 4 threads |

Accuracy matters less than for subtitles, because the words themselves come from the book. On a public domain recording of *Alice in Wonderland* (3 h 10 min) the default model timed all but 5 of the sentences in its chapters, half of them within 0.06 seconds of where the reader starts the sentence and 98 % within one second.
