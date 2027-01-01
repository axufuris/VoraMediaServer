# Comic files

`src/Vora.Application/Comics` reads comics from a file path. It knows nothing about libraries or the database.

## Reading

`IComicReader` (`ComicReader`) gives the format, page count, cover and `ComicInfo.xml` (`ReadAsync`), the measured pages in natural order (`GetPagesAsync`), one page (`GetPageAsync`) and the cover (`GetCoverAsync`). Measuring reads only the first 16 KB of a page (256 KB when the size comes later), four pages at once and without read-ahead, so a large comic on a network share opens quickly.

- `ReadAsync` is the fast one for scans. `GetPagesAsync` has to look at every page, so call it when a comic is first opened and keep the result.
- A width goes up to the next of `ComicPageWidths.Steps`. Pages are never made larger. Without a width the original bytes come back.
- A page wider than it is high is a double page, unless most pages are, or when `ComicInfo.xml` says so.
- `jpegOnly` gives every page as JPEG, for apps that can't show the other formats (Roku, some TVs). Without it a page that needs no resizing keeps its format.
- AVIF pages become JPEG when a width or `jpegOnly` is asked for. `AvifDetails` reads the size and turns from the file, and the server's FFmpeg draws it (`IAvifDecoder`, `FFmpegAvifDecoder`). FFmpeg ignores turns and flips, so `ComicPicture` applies them. It needs a real file: a pipe fails when the transparency is stored before the picture. Transparency is dropped.
- JPEG XL pages and AVIF pages made of tiles or cropped can't be drawn here: jellyfin-ffmpeg has no JPEG XL decoder and draws only the first tile. They are sent as they are, or refused as `Unsupported` with `jpegOnly`. JPEG XL pages are listed without a size.
- Every refusal is a `BookFileException` with a `BookFileProblem`.

| File | Read with |
| --- | --- |
| CBZ | `BookArchive`, see [book-files.md](book-files.md) |
| CBT | `System.Formats.Tar` |
| CBR, CB7 | SharpCompress |
| PDF | PDFium, in another process |

The real type comes from `BookFileSniffer`, so a zip named `.cbr` opens. Solid CBR and every CB7 can only be read from start to end, so the first page asked for unpacks the whole comic into the cache.

SharpCompress loops forever on some cut short RAR files. `LoopGuardStream` sits under it and stops that. Keep it there.

## Cache

`ComicPageCache` takes a folder and a size limit. It removes the pages used longest ago until 90% of the limit is left, and never those of a comic being unpacked, so it can go over the limit for a moment. File names carry the comic's size and time, so a changed file never shows old pages. Call `Remove(path)` when a comic goes away.

## PDF

PDFium is native code reading untrusted files, so `PdfPageProcess` starts this same program again with `--vora-pdf-pages` and stops it when it takes too long or too much memory. `Program.cs` has to hand that switch to `PdfPageHost` before anything else runs, or the child would start a second server.

The `bblanchon.PDFium` packages only bring native files. `Vora.Application.csproj` copies the three Vora ships to `pdfium/<system>-<processor>/`. On other systems PDFs are refused as unsupported. The same process draws PDF ebooks and reads their title, author and contents (`GetFactsAsync`).

## Names

`ComicFileNames.Read(relativePath)` gives the series, kind, volume, issue, years, title and scan group from the path inside the library. The file name wins and folders fill in what it leaves out. An issue is text (`1.5`, `12A`, `½`); `IssueOrder` is the number to sort by.
