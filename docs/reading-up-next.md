# Up next for books, the spoiler guard and the reading settings

What a reader is offered at the end of a book, and the profile settings of reading. Code: `Vora.Application/Books/UpNext`, `SpoilerGuard` in `Vora.Infrastructure`, `components/Books/BookUpNextCard.tsx` and `useNextBook.ts` in the web app.

## Up next

`GET /api/books/{bookId}/up-next` answers a `BookUpNextVM`; `kind` is:

- `NextBook`: the first unfinished book after this one in its series that the reader may open, in the same format when it is here in both. A book read in another edition counts as read.
- `NextSeries`: this was the last book of its series on this server. `book` is the first unfinished book of the series that follows it, or null when this server doesn't have it; then `seriesName`, `pageUrl` and `credit` say what it is. `credit` is null for a source that requires none, such as Wikidata. `hasMissingBooks` is true when the finished series has later books that aren't here.
- `None`: nothing follows. Also for a book without a series or a number.

**Which series follows** comes from Wikidata (`WikidataSeriesProvider`, plugin `wikidata_series`, type `BookSeries`, no key): a series is taken only when its name and author both match, and the series it is *followed by* is the next one. The name and the author are sent, with the plugin's **Contact** in the `User-Agent` as Wikimedia asks (`WikimediaContact`, shared with Wiktionary, `docs/dictionary.md`): Vora's repository page unless an admin enters another address. Answers are kept in memory for 7 days (`BookSeriesCache`), "not found" too; an unreachable Wikidata is asked again next time. Requests are spaced and a reader never waits longer than 15 seconds. The same plugin tells which books are one under two titles (`docs/joining-books.md`). Call it when a book ends or a finished book's page opens, never for a list.

A restricted reader isn't told about a series they can't open. Comics have no next series: their reading order already covers a series' runs (`docs/comics.md`).

A playlist comes first: while the playlist a title was opened from still has an unfinished one, that is what the ending and auto-play offer, and the series is not asked (`docs/playlists.md`).

## Spoiler guard

`UserProfile.SpoilerGuard`, off by default. In a series the reader has started, every later book or issue loses its cover and description until it is reached: it is in progress, or it is the one right after the furthest finished one. A series nobody started shows everything, and so does a book without a number. Collected editions are a shelf of their own.

- `ISpoilerGuard.FindHiddenAsync(profileId, itemIds)` is the one rule. Repositories call `SpoilerGuard.HideAsync` on the view models they return; a hidden one has `hidesSpoilers: true`, `coverUrl: null` and `overview: null`. **A new list of books or issues must do the same**, or go through `IBookRepository.GetItemsAsync`. A playlist's picture leaves hidden covers out, and the catalog for reading apps leaves their summaries out.
- The server hides them, so an app that doesn't know the setting still shows nothing. It draws its usual placeholder; an app that knows `hidesSpoilers` says why.
- Not hidden: titles, a series' own cover (its first book's), and the release calendar.
- Finishing a book or issue shows the next one. A screen that loaded the next one earlier asks again after the finishing save.

## Reading settings

`GET` and `PUT /api/users/profiles/me/reading-preferences` (`ReadingPreferencesVM`, a field left out is unchanged), and the `reading` group of the defaults for new profiles and the admin's edit (`docs/client-settings.md`).

| Field | Default | What it does |
|---|---|---|
| `linkedEditionsShareMarks` | on | marking an e-book read or unread marks its audiobook too, and the other way around; finishing one also takes the other off Want to Read |
| `autoPlayNextBook` | off | 10 seconds after an audiobook ends, the next one in its **series** starts. Never a new series, never an e-book, and not when the sleep timer ended the book |
| `spoilerGuard` | off | above |

`autoPlayNextBook` is the app's to follow: the server only stores it. The web's countdown is `useNextBook`; it runs in the small player too, and Cancel stops it.
