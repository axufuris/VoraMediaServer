# Book and comic metadata

Where the details of audiobooks, ebooks and comics come from: four built-in plugins behind two interfaces. Nothing outside `Vora.Plugins` talks to these services. Which series follows another comes from Wikidata, `docs/reading-up-next.md`.

## The plugins

| Plugin id | Class | Library kinds | Gives | Needs |
| --- | --- | --- | --- | --- |
| `openlibrary_books` | `OpenLibraryBookProvider` | EBook, Audiobook | title, authors, series, description, publisher, year, ISBNs, subjects, rating, cover, author photo and biography | nothing |
| `audnexus_books` | `AudnexusBookProvider` | Audiobook | all of that for Audible's audiobooks, plus narrators, length, abridged or not, and chapters | nothing; `region` picks the Audible store (default `us`) |
| `metron_comics` | `MetronComicProvider` | Comic | series, issues, creators, characters, teams, story arcs, age ratings, covers | `api_token` |
| `comicvine_comics` | `ComicVineComicProvider` | Comic | the same, without age ratings | `api_key` |

All four are system plugins and on by default. Metron and Comic Vine stay idle until they have a credential (`IsConfiguredAsync`).

## The interfaces

`IBookMetadataProvider`: `FindBookAsync` (one sure match), `SearchBooksAsync` (a list for a person to choose from), `GetAuthorAsync`, `GetChaptersAsync` (by ASIN; NotFound unless the provider has chapters).

`IComicMetadataProvider`: `FindSeriesAsync`, `SearchSeriesAsync`, `GetSeriesIssuesAsync` (every issue of a run, a page of 100 per request), `FindIssueAsync`, `GetPicturesAsync` (pictures of story arcs, characters, teams or creators by the source's ids; `PicturesPerRequest` at a time, 0 for a source whose pictures are not used).

Every call answers a `CatalogAnswer<T>`:

- **Found**, with `Value`.
- **NotFound**: the service answered and has no sure match. It can be stored, so the title is not asked about again soon.
- **Unavailable**, with a `Problem` and, for a rate limit or an outage, `RetryAtUtc`. Never store it as "no match". A caller that works through a library stops asking that provider until `RetryAtUtc`.

`Credit` is the line and link to show wherever a provider's data is shown. Only a source whose terms require one has it (see Terms). Metron also sends `TextSources` with a record whose text came from elsewhere; show those next to the description.

## Matching

`BookMatcher` and `ComicMatcher` choose, and answer nothing when two candidates are equally good.

- **Books**: an id the file carries comes first (provider id, ASIN, ISBN). An ISBN's book must still share the file's title, because files carry wrong ISBNs. By name, the title must match and so must an author; with no author, the year must match. Audiobooks then go by narrator, then by the nearest length.
- **Comics**: a stored id, then a Comic Vine id (ComicInfo.xml carries one; Metron looks it up too), then the name with the start year, which may be one year out. With no year, only a single candidate is accepted. A collected edition is told from the single issues of the same name.
- **Names** (`CatalogNames`): case, accents, punctuation, `&` and a leading article don't count, a subtitle may be missing on either side, and "Last, First" and initials match the full name.

## Filling in a library

`BookDetailsManager` and `ComicDetailsManager` ask the sources for what the files lack. The task is **Looking up details** (`QueueLookUpBookDetails`, one for all three library types). It is queued after a book scan that left something to ask, by **Refresh Metadata** on a book library (reads ebook and audiobook files again, then asks about everything again), and by `ScheduledJobWorker` when a source that had to be left is free again (`ICatalogRetries`).

- **What is known** is one `CatalogLink` per book, comic run, comic issue or author and source: the source's id, or none for "no match" (asked again after 30 days), when it was asked, and `Supplied`, the details that came from it.
- **The file wins.** A source fills only what is empty, and may later change only what it supplied. A locked field is never touched. A scan that finds a detail in the file takes it back from the source. A file that turns out to be another title loses everything that was supplied.
- **Genres are the exception.** A source's genres replace the file's, and a later scan leaves them alone. The file's are used when no source has any: EPUB, Kindle and Calibre subjects and the audiobook genre tag (`Book.GenreNames`), and ComicInfo's `Genre` (`ComicIssue.Keywords`). `FileGenres` splits them ("FICTION / Sea Stories / General"), drops subject codes and words that only name the format, and keeps 12. `null` means the file was never asked and an empty list that it has none, so a library scan reads just the genres of titles scanned before this existed (`FileGenreFiller`), without reading the rest of the file or asking a source again.
- **Doubled records.** Open Library often holds a book several times. "X; or, Y" counts as X, and of records that fit equally well the one with the most ratings wins, before the nearest year. A rating from fewer than 5 people is not shown.
- **Books** take details from every source, the audiobook one first. Chapters are taken only when the lengths agree to 5 seconds.
- **Comics** use one source per run: the second is asked only when the first has no match. Issues are matched by number in that run, and only issues that lack details are asked about, one request each. Annuals, specials, ranges and collected editions of a run of issues are left to their files.
- **Pictures of story arcs, characters, teams and creators** come last in the run, the most used first. An issue's answer carries the source's id of each, kept as a `CatalogLink` on the `ComicTopic` or the person, and the picture is asked for by that id, never by name. Only Comic Vine's are used, 100 in one request (see Terms). The picture is downloaded and kept, and never replaces one that is there. No picture is asked about again after 30 days. Without one, Vora shows issue covers instead (`docs/drawn-covers.md`).
- **Names without an id** come from comics Metron filled in, or from comics looked up before ids were kept. Vora asks Comic Vine about them by itself (`AskForNamesAsync`): the comics with the most such names first, skipping each whose names were all asked about already, so few questions cover a library. A comic needs a Comic Vine id, which Metron, ComicInfo.xml or an earlier lookup gives. Only ids are taken from that answer. Each comic is asked about once since `ReadingRules.Pictures`; raise its version to ask again. A name Comic Vine lists differently is kept without an id and not asked about in the next comic. When the hourly limit is spent, the rest goes on after it. This starts after a scan, at every start, and when the plugin's settings are saved.
- **A wrong ISBN.** When the book an ISBN gives has another title, the title and author are searched first, and the ISBN's book is kept only when that finds nothing. A refresh does the same with a stored match that has another title.
- **Joining** authors, editions and series by these ids is in `docs/joining-books.md`.
- **One failed request** skips that title, and the library is asked about again after an hour. **An unavailable source** is left for the rest of the run. What was found stays, and nothing is stored as "no match".

An admin can pick the match: `GET /api/books/{id}/matches` and `POST /api/books/{id}/match`, `GET /api/comics/runs/{id}/matches` and `POST /api/comics/runs/{id}/match`. It replaces everything supplied before. `POST .../refresh-details` asks again. In the web app these are **Fix match** and **Refresh details** in a book's menu (`BookMatchModal` on the shared `CatalogMatchModal`).

`ICatalogCredits` turns links into the `credits` on a book, person, comic series and issue. They are empty for a source that requires none, and every client has to show the ones it gets (see Terms). `GET /api/comics/picture-credits?libraryId=` answers the lines for the library's lists of `storyArcs`, `characters`, `teams` and `creators`: a client shows each under its own list. An older server answers 404, which means none.

## Being a good guest

Every request passes the plugin's `CatalogGate`, shared by the whole server:

| Service | Its limit | What Vora does |
| --- | --- | --- |
| Open Library | 1 request a second without a contact address in the User-Agent | spaces requests a second apart |
| Audnexus | 300 a minute, per its headers | spaces requests and reads the headers |
| Metron | 20 a minute and 5,000 a day per account | spaces requests and stops when a header says a limit is spent |
| Comic Vine | 200 an hour for each kind of lookup, and it blocks bursts | counts each kind, and spaces requests over a second apart |

A pause of up to two minutes is waited out inside the call; a longer one answers Unavailable at once. Five failures in a row pause the plugin for 15 minutes. A refused credential is not sent again until it changes or Test Connection passes. The plugin switch stops every request, and the providers check it themselves.

The HTTP clients have no retry handler: a retry outside the gate would not be counted.

Requests carry the User-Agent `Vora/<version>` and the title, author, ISBN or id being looked up. They never carry who runs the server. Metron's token goes in the `Authorization` header. Comic Vine accepts its key only in the address, so addresses are never logged.

## Terms

Read on 2027-01-01. A credit is shown only where the terms require it.

- **Open Library** asks for no bulk downloads. It claims no rights over its data, and calls a link back "appreciated" but not required, so none is shown.
- **Audnexus** calls this API its legacy one and keeps it running for existing apps. It asks for no credit, so none is shown.
- **Wikidata** (which series follows another, `docs/reading-up-next.md`) is CC0, so none is shown.
- **Metron**'s data is CC BY-SA 4.0: the credit and the record's own sources stay. Its pictures are not under that licence: they belong to their publishers, and Metron leaves using them to each app, so Vora takes none.
- **Comic Vine**'s keys are personal and for non-commercial use, and it asks for a link back on every page that uses its data: the credit stays. It also forbids editing its pictures, so they are never part of a combined cover.

## Tests

`tests/Vora.Application.Tests/Plugins/Catalog/` runs every provider against faked answers (`CatalogTestHost`, with a clock that waits instantly). No test calls a service.
