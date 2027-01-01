# Serving ebooks to the reader

`src/Vora.Application/Books/Reading` turns a book file into what the e-book reader loads: a Readium manifest, a positions list, cleaned pages and narration timings. It takes file paths, never book ids, and knows nothing about accounts. The endpoints decide who may read what. It builds on [`book-files.md`](book-files.md).

## What to call

`IEbookShelf.Open(bookPath, convertedFolder, token)` returns an `Ebook`. Register the shelf as a **singleton**, because it keeps the 16 books read last.

| Member | Gives |
| --- | --- |
| `Manifest` | `manifest.json`, served as `EbookManifest.MediaType`. Links are `content/<path in the book>`, URL-encoded. |
| `Positions` | `positions.json`, served as `EbookPositions.MediaType`. One position for every 1,024 bytes of a page, or one for each page of a fixed-layout book. |
| `Read(pathInBook)` | One page, picture, style, font, sound or video with its content type. Takes the decoded path after `content/`. `null` means answer 404. |
| `ReadDocument(pathInBook)` | One page as JSON for the TVs, which can't show HTML. See [`reading-documents.md`](reading-documents.md). |
| `NarrationAudio` | The book's own narration files, in the order the timeline plays them. Empty when it has none. |
| `OpenNarrationAudio(path)` | One of those files, to build the stream from. |
| `Narration(lengths)` | `narration.json`. Give it the measured length in seconds of every file in `NarrationAudio`. `null` means the book has none. |

When several chapters share one file, their contents entries in `manifest.json` carry `properties.progression`: how far into the file each one starts, 0 to 1 (`ContentsPlaces`). The reader uses it to name the chapter the page is in.

Failures are a `BookFileException`: a protected book is `Protected`, a PDF or comic is `Unsupported` (a PDF is read as pages, `docs/ebooks.md`).

The narration's `begin` and `end` are on one timeline made of the `NarrationAudio` files one after another. The stream must join them in the same order, or the highlighting drifts.

A book without narration can be read along with an audiobook instead: [`read-along.md`](read-along.md).

## A book's own narration

Some EPUBs bring a recording and the time of each sentence (media overlays). `manifest.json` then has two more `links`, and the routes under the book's `baseUrl` answer them:

| `rel` | Address | |
| --- | --- | --- |
| `narration` | `narration.json` | `[{href, audio, items: [{fragment, begin, end}]}]`, in seconds on the one timeline. `fragment` is an `id` in the page. |
| `narration-audio` | `narration/index.m3u8` | The recordings joined into one HLS stream, made like an [audiobook's](audiobooks.md). `narration/1.5/index.m3u8` plays at that speed, for apps that can't change it. Divide the times by the speed there. |

- `EbookNarrationSound` takes the recordings out of the book the first time and measures them, so that answer can take a few seconds. Open the book without waiting for it.
- They are kept in the audio cache as `narration_<hash>` for a day after they were last used.
- **A recording's first bytes must be those of MP3, AAC, MP4 or Ogg** (`NarrationSoundFormat`). FFmpeg would follow a playlist that only calls itself an MP3 to other files on the server. One that fails, or can't be measured, is left out with its sentences.

## Read aloud by a voice

`GET /api/books/{id}/read-url?readAloud=true` answers a `baseUrl` for a book that [one of Vora's voices](voices.md), or the device's own, reads. It can't be combined with `audiobookId` (400).

- `content/` and `document/` carry the sentence ids that [read-along](read-along.md) uses.
- `narration.json` is `[{href, items: [{fragment, begin, end, text}]}]`. **`begin` and `end` are not seconds**: sentence n runs from n to n + 1 through the whole book, so an app moves the light by counting sentences. `text` is what the voice says (`SpokenPages`: no soft hyphens, pictures or note marks).
- There is no `narration-audio` link, because there is no sound yet. The app asks for it one sentence at a time.
- A book with its own recording answers as it does without `readAloud`, and so does any book for an account without read-along.
- The list takes 0.3 seconds and about 2.7 MB before compression for a novel of 250,000 words.

The web asks for every book this way. `useVoiceNarration` plays the sentences as a `ReadAlongPlayer` whose seconds are sentence numbers. It asks for the next six sentences **one after another**: the server speaks one text at a time, and asking for all of them at once can put the next sentence last. Books in other languages than English use the device's voice. A linked audiobook comes first, then the book's own recording, then the voice.

## The cache

- Parsed books are kept by path, size and change time, so a replaced file is read again. No file stays open between requests.
- A MOBI or AZW3 file is converted once into `convertedFolder`, under a name made from the same three values. Converting again after a change removes the older copy. The caller measures and cleans the folder.
- Raise `ConversionVersion` in `EbookShelf` when a change to the conversion should reach books already converted.

## Cleaning

The web app shows pages from blob addresses, where no content security policy applies, so the cleaning has to be complete by itself. **Everything works from lists of what is allowed.** Add to a list only with a test.

- **Pages** (`PageCleaner`): allowed HTML, SVG and MathML elements and attributes only. Scripts, event handlers, form controls, frames, plugins, SVG animation, `base` and refresh are gone. Other unknown elements are replaced by what they contain.
- **Addresses** (`EbookAddresses`): each one is resolved inside the book, must name a file of the right kind in the book's manifest, and is written out again. Everything else is dropped. Small PNG, JPEG, GIF and WebP pictures written into the page are kept.
- **Links to websites** lose their `href`. The address moves to `data-vora-link`, so the reader can ask before opening it.
- **Styles** (`StyleCleaner`): read the way a browser reads them, escapes included, in style files, `<style>` and attributes. Addresses are resolved as above.
- **Pictures and fonts** are served by what their bytes are, not by what the book calls them.
- A page that isn't well-formed XML is repaired first. Every page is written out as XHTML that also reads correctly as HTML.

Limits: 64 MB for a file, 8 MB for a style, 32 MB for a page.

Cleaning was also checked in a real browser with no security policy: a page with 50 different ways to load something from outside or run a script did neither once cleaned.
