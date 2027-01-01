# Reading apps: OPDS and KOReader sync

Reading apps such as KOReader can browse the books and comics on a server over OPDS, and keep a reader's place in step with Vora through KOReader's own progress sync. Code: `Vora.Application/ReaderApps`, `ReaderAppEndpoints`, `ReaderAppAuthenticationHandler`, `ReaderAppRepository`.

## Turning it on

- **Off by default.** `ServerSetting.EnableReaderApps`, the *Allow reading apps* switch under **Admin → Webhooks & API Keys → Reading Apps**, flag `readerApps` in `GET /api/server/features`. While it is off every address below answers 404, no key is looked up, and the *Reading apps* tab is gone from each profile's settings. The keys are kept, so they work again when it is turned back on.
- `UpdateFeatureFlagsRequest.ReaderApps` is nullable: a client that doesn't know the switch leaves it as it was.
- **Downloading files** needs the account permission *Allow book downloads* (`Users.CanDownloadBookFiles`, claim `canDownloadBookFiles`, **off** by default, copied by access templates, always on for an admin). Without it the catalog has no e-books, comics carry no file links and can only be read page by page, and a file address answers 403.

## Keys

- Each profile makes its own under **Settings → Reading apps** (`GET /api/reader-apps`, `POST /api/reader-apps/keys`, `DELETE /api/reader-apps/keys/{id}`), at most 20. A key is four groups of five easy-to-type characters, shown once.
- The app sends it as the **password**; the user name is ignored. OPDS sends Basic authentication. KOReader's sync sends the MD5 of the password in `x-auth-key`. The server stores one hash that serves both: SHA-256 of that MD5 (`ReaderAppKeyFormat`). The key is random, so MD5 in the middle weakens nothing.
- **A key acts as its profile.** The claims come from `ProfileAccessClaims`, the same as the profile's token, so libraries, rating limits, *block unrated* and the account's permissions all apply. `isAdmin` is always false. A disabled account's keys stop working. Outside the profile's [allowed hours](users-and-access.md#allowed-hours) every address but saving a place answers 403 with the reason.
- The `ReaderApp` scheme is only on `/opds` and `/koreader`. A key opens nothing under `/api`, and a profile's token doesn't open the catalog.
- Wrong keys are limited per address (`ReaderAppAttempts`, the same limit as API keys), then answered 429.
- Access schedules are applied by Vora's own apps, not by the server, so they don't limit a reading app.
- Backups leave keys out, like API keys.

## The catalog

| Address | What |
|---|---|
| `/opds` | OPDS 1.2, Atom |
| `/opds/v2` | OPDS 2.0, JSON, the same feeds |
| `…/continue` | Started books and comics |
| `…/books`, `…/books/new`, `…/authors`, `…/authors/{id}`, `…/series`, `…/series/{id}` | E-books |
| `…/comics`, `…/comics/new`, `…/comics/{seriesId}` | Comic series, and the issues of one |
| `…/search?q=` | Both (`query` in OPDS 2.0). `/opds/search.xml` is the OpenSearch description |
| `/opds/files/{itemId}/{fileId}` | The original file, with ranges |
| `/opds/pages/{issueId}/{fileId}/{page}?width=` | One comic page as a JPEG, counted from 0 (OPDS Page Streaming) |

- `OpdsCatalog` builds one `OpdsFeed`; `OpdsAtom` and `OpdsJson` write it. Pages hold 50 entries. Addresses are relative to the server, with its path base.
- Protected books are listed without a file. Audiobooks aren't listed.
- Streaming a page does **not** save the place: apps fetch pages ahead, which would mark comics as read. The feed does carry the page the reader is on.
- Covers use the anonymous artwork thumbnails.

## KOReader's place

KOReader's sync server address is `/koreader`. `GET /koreader/users/auth`, `GET /koreader/syncs/progress/{document}`, `PUT /koreader/syncs/progress`. `POST /koreader/users/create` is refused with a message that says where to make a key.

- **Which book.** KOReader names a file by a fingerprint: the MD5 of 1 KB samples at 0, 1 KB, 4 KB, 16 KB and so on, or the MD5 of the file's name when the reader picks that. `ReaderAppFiles` stores both per file. A file is fingerprinted when it is downloaded from the catalog; when an unknown fingerprint arrives, a task goes through the files that have none or have changed size, at most every 10 minutes. Until then the place is kept and given back to KOReader, and it reaches Vora the next time KOReader sends one.
- **Saving** stores KOReader's own place (`ReaderAppPlaces`, one per profile and document) and moves the profile's place in Vora, so Continue Reading and every app follow. Comics send a page number. E-books send a pointer such as `/body/DocFragment[3]/body/div/p[2]/text().14`.
- **Asking** gives back KOReader's own place, unless the profile has read on in Vora since. Then it is a pointer to the paragraph Vora is at, with Vora's device name.
- `KoreaderPlaces` converts between the two. `DocFragment[n]` counts the spine items from 1, the non-linear ones too. A place in Vora is a fraction of a page's letters, so a pointer leads to the paragraph, not the exact word. A pointer that can't be followed falls back to KOReader's percentage.
- MOBI and AZW3: KOReader numbers those differently, so a place from KOReader arrives by percentage and only KOReader's own place is given back.

## Tables

Migration `AddReaderApps`: `ReaderAppKeys`, `ReaderAppFiles` (derived) and `ReaderAppPlaces`, with the three switches as columns on `ServerSettings`, `Users` and `AccessTemplates`, all off.

## Tests

`Vora.Application.Tests/ReaderApps` (formats and place conversion), `ReaderAppEndpointTests` (keys, switches, permissions), and the reading app tests in `PostgresEbookTests` and `PostgresComicTests`.
