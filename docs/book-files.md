# Reading book files

`src/Vora.Application/Books/Files` opens book files that people put in a library and treats every one as hostile. It has no database, no settings and no DI registration: callers use the types below directly. Nothing here writes to the book's folder.

## What to call

| Need | Call | Notes |
| --- | --- | --- |
| Is this file what its name says? | `BookFileSniffer.Check(path)` | Reads the first bytes only. `IsBook`, the real `Format`, and a `Reason` for the admin when refused. |
| Metadata, chapters, cover, pages of an EPUB | `EpubFile.Open(path)` | `Book` (metadata, spine, contents, landmarks, page direction, fixed layout), `Protection`, `ReadCover()`, `ReadResource(path)`, `OpenResource(path)`. |
| A Calibre `metadata.opf` beside the book | `OpfReader.ReadMetadata(bytes)` | The same reader the EPUB package uses. |
| Metadata and cover of a MOBI or AZW3 | `KindleFile.Open(path)` | `Metadata`, `Format`, `Protection`, `CanConvert`, `ReadCover()`. |
| MOBI or AZW3 to EPUB 3 | `KindleFile.ConvertToEpub(stream, token)` | The same input always gives the same bytes, so the result can be cached by content. |
| Entries of a ZIP comic | `BookArchive.Open(path)` | `Entries`, `OpenRead`, `ReadBytes`. Entries keep the archive's order. |
| Size and type of a picture | `BookImage.Read(bytes)` | Reads the header only and refuses more than 100 megapixels. |
| ISBN and ASIN | `BookIdentifiers` | ISBN-10 becomes ISBN-13, and check digits must be right. |

Every failure is a `BookFileException` with a `BookFileProblem`. Catch that one type.

## Things callers must know

- **Pages are not cleaned.** A page from a real EPUB can hold scripts and remote links. Serve it under a strict content security policy or clean it first. Converted Kindle pages have scripts, event handlers and remote pictures removed, but their styles are the book's own.
- **`Description` is raw** and is often HTML.
- **A comic's real format is reported.** A `.cbr` that is really a ZIP is accepted as `ComicZip`, because that mistake is common. Any other mismatch is refused.

## Limits

`BookArchiveLimits` holds them, and each can be passed in: 20,000 entries, 512 MB for one entry, 4 GB in all, 200 times compression for entries over 8 MB, 32 MB and 256 levels of XML, 100 megapixels.

- `ZipDirectory` counts the entries before `ZipArchive` loads them, following the ZIP64 directory when there is one.
- One name containing `..` refuses the whole archive.
- An entry that unpacks to more than it declares stops with an error (`BoundedReadStream`).
- XML never loads anything external. Document type declarations are **skipped, not refused**, because EPUB 2 contents files carry one. Entities they declare are never expanded, so a file that uses one is refused as damaged. Named HTML entities such as `&nbsp;` are turned into characters first.
- Kindle files have their own caps on text, fonts, index entries, inline drawings and phrase depth. Chapters may not add up to more than the book's text.

## Protection

Vora reports protection and never removes it. Reading a page or converting a protected book throws `Protected`; its metadata stays readable.

`META-INF/encryption.xml` alone does not mean a book is protected. Two algorithms only scramble the start of embedded fonts, and `ReadResource` restores those fonts: `http://www.idpf.org/2008/embedding` (1,040 bytes, SHA-1 of the book's identifier) and `http://ns.adobe.com/pdf/enc#RC` (1,024 bytes, the book's UUID). Any other algorithm is protection, named from the file beside it: Readium LCP (`license.lcpl`), Apple FairPlay (`sinf.xml`), Adobe ADEPT (`rights.xml`) or Unknown. An `encryption.xml` that can't be read counts as Unknown.

For Kindle files it is the encryption field of the book's header.

## Kindle conversion

- **MOBI 6** (`MobiBook`): one long loose HTML text. `MarkupReader` makes it well formed and splits it at `mbp:pagebreak`. Links by byte position become anchors. Chapters come from the contents index, then the contents page the guide names, then any page that is mostly links, then headings.
- **KF8 / AZW3** (`Kf8Book`): chapters are rebuilt from skeletons and fragments, and `kindle:` links to styles, fonts, pictures and positions become ordinary ones.
- **A file that holds both** uses the KF8 book. Its boundary record is checked, because the header's pointer is sometimes wrong.
- **Not converted**: Print Replica (a PDF inside), Topaz and KFX.
- Some old scanned books have no page breaks, headings or contents at all. They become one page with one contents entry, which is all the file says.

The format was learnt from [KindleUnpack](https://github.com/kevinhendricks/KindleUnpack) (GPL-3.0), which documents it better than anything else. This is a separate implementation.

## Tests

`tests/Vora.Application.Tests/Books/Files` builds every book in code (`EpubBuilder`, `KindleBuilder`), so no real book is in the repository. `DamagedFiles` changes random bytes in a good book, and the only failure allowed is `BookFileException`.
