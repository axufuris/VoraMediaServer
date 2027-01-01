# Reading documents for the TVs

Apple TV has no web view and Roku has no HTML engine, so they can't show an e-book's pages. For them, `Vora.Application/Books/Reading/Documents` turns one page of a book into a **reading document**: flat JSON that an app draws with its own text. It builds on [`ebook-reading.md`](ebook-reading.md) and reads the cleaned page, so nothing the cleaning removes can come back.

## What to call

`Ebook.ReadDocument(pathInBook, token)` takes the same decoded path as `Read`. It returns a `ReadingDocument`, or `null` when the path isn't a page (answered with 404).

| Address, under a book's `baseUrl` ([`ebooks.md`](ebooks.md)) | Answer |
| --- | --- |
| `document/<path in the book>` | The page's document, as `ReadingDocument.MediaType`. |
| `picture/<path in the book>?side=1080` | A picture of the book as JPEG, or PNG when it is see-through (`TvPicture`). Neither side is longer than `side`, which is 2048 when left out and at most. 404 for an SVG: show its `alt`. |

`<path in the book>` is an `href` of the manifest or a document without its `content/`. The address carries the permission, so neither needs a header.

- The manifest, contents, positions and narration stay as they are. A document's `href` is the page's `href` in the manifest.
- A full-length chapter takes a few milliseconds and 10 to 25 KB, so it can be made on request.
- Fixed-layout books belong on the TVs as page pictures. Their documents hold only the pictures and loose text, without the layout.

## The document

Anything `false`, `0`, empty or at its default is left out, except where the table says "always".

| Field | Meaning |
| --- | --- |
| `version` | `1`. An app that meets a higher number says it needs an update. New optional fields don't raise it, so ignore fields you don't know. |
| `href` | Always. The page, such as `content/OPS/one.xhtml`. |
| `language`, `isRightToLeft` | Of the whole page. |
| `scripts` | The writing used beyond Latin, Greek and Cyrillic, as ISO 15924 names: `Hani`, `Hira`, `Kana`, `Hang`, `Arab`, `Hebr`, `Thai`, `Deva` and others. Lets an app fetch a font before it draws. |
| `blocks` | Always. What to draw, top to bottom. Never nested. |
| `notes` | `[{id, blocks}]`: footnotes kept out of the text, to show when their mark is picked. |
| `anchors` | `[{id, block, sentence, lastSentence}]`: where each `#id` is. See Places. |

### Blocks

| Field | Meaning |
| --- | --- |
| `kind` | Always. `paragraph`, `heading`, `preformatted`, `image`, `table`, `rule`. Draw the text of a kind you don't know as a paragraph. |
| `at` | Always. How far into the page the block starts, 0 to 1. |
| `level` | Of a heading, 1 to 6. |
| `quote`, `indent` | How many quotes and lists the block is inside. |
| `marker` | `•`, `3.`, `c.`: drawn before the first block of a list item. |
| `align` | `center` or `end`. `end` is the right in a left-to-right block. |
| `isCaption` | The caption of a picture or table next to it. |
| `hasGapBefore`, `startsPage` | The book leaves an empty line here, or starts a new page. |
| `language`, `isRightToLeft` | Only when they differ from the document's. |
| `sentences` | The text of a paragraph, heading or preformatted block. |
| `image` | `{href, type, width, height, alt}`. Without `href` the picture can't be shown: show `alt`. |
| `rows` | Of a table: rows of cells `{sentences, isHeader, columns, rows, align}`. `columns` and `rows` say how many the cell spans. |

Tables that only place things on the page (one column, pictures or other tables inside) come as ordinary blocks.

### Sentences and runs

A sentence is `{id, runs}`. Ids count up from 0 through the page, notes last. Joining the runs of a block gives its text, spaces included. A sentence longer than 220 characters is split at a pause, so read-along never lights up half a screen for long. `\n` is a line break.

A run always has `text`. It may have `bold`, `italic`, `underline`, `strike`, `mono`, `capitals` (draw as capitals or small capitals), `raise` (`superscript` or `subscript`), `ruby` (the reading above Japanese text) and `image` (a picture inside a line; its `text` is empty). Headings don't say `bold`.

Links:

- `href`: a place in the book, as in the manifest, with `#id` when it has one.
- `web`: a website. Ask before opening it, or show the address.
- `isNote`: the link is a note's mark. Look for the id in the `notes` of the document it points to. If it isn't there, show the block its anchor names.

## Places

- **Link or contents entry**: open the page's document, find the id in `anchors`, go to its `sentence`, or to its `block` when it has none. An id that isn't there means the top.
- **Narration**: an item's `fragment` is an anchor. For times made by Vora, take the document from `ReadDocumentWithSentences` ([`read-along.md`](read-along.md)), whose anchors include them; the sentences are the same. Light up `sentence` to `lastSentence`.
- **Saved place**: save the same Readium locator as the web reader. `href` is the document's, `locations.progression` is the `at` of the first block shown plus how far the page starts into it, and `text.highlight` is the first words shown.
- **Going to a locator**: find `text.highlight` first, then use `progression`. Compare without any spaces or line breaks, because the web reader quotes the page as it is written, where a line can end anywhere.

## What changes the text

Runs of spaces become one. Soft hyphens and zero-width spaces are dropped. Printed page numbers (`pagebreak`) are dropped and keep their anchor. Elements the book hides are left out. Bold, italic, alignment and the like are read from the book's styles too (`PageStyles`): element, class and id selectors, nested with a space or `>`. Other selectors, colours, sizes and fonts are ignored.

**Sentence ids must stay the same for the same file**, because an app may keep one while a book is open. Raise `CurrentVersion` when a change to `SentenceSplitter` or to the text moves them.

Pictures keep the book's own format and size. Roku opens at most 2048 pixels a side and neither TV draws SVG, so the TVs ask for `picture/` and not `content/`.
