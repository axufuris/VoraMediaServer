# Books, audiobooks and comics in Discover

Discover has a section for each kind a server has a library for: `Screen` (movies and shows), `EBook`, `Audiobook` and `Comic` (`DiscoverySections`). Nothing needs a key. Requests are in [`book-requests.md`](book-requests.md), provider plugins in general in [`plugins.md`](plugins.md).

## Who sees it

Reading rows, titles and search answer only when all of these hold (`ShowsReadingDiscovery`, `DiscoveryManager`):

- the client sends `reading-discovery` in `X-Vora-Capabilities`. An older app would draw a book as a film;
- the server has a library of that kind (`IReadingDiscovery.GetSectionsAsync`);
- the profile has no limits. The sources carry no age rating, so a limited profile gets no reading section at all.

`discover` in `/api/server/features` is true for such a client even when no film provider has a key.

## Where rows come from

| Provider | Section | Rows |
| --- | --- | --- |
| `openlibrary_discovery` | EBook | Trending, new, and six subjects |
| `librivox_discovery` | Audiobook | Popular, new, and three genres. Free public domain recordings, one recording per book in a row |
| `anilist_discovery` | Comic | Trending, popular and top manga |
| `vora_reading` ("This server") | all | Next in your series, more by your authors, popular on this server. Comics have only the last |

`vora_reading` is not a plugin. `ReadingDiscovery` answers it from the library and the profile's own reading, so its rows are made for each profile.

A plugin provider says which sections it serves with `IDiscoveryProvider.Sections` (`Screen` unless it says otherwise) and puts `Section` on each row. A row with `IsOnByDefault` shows before an administrator has saved the page. `CatalogShelf` keeps each list for 24 hours and makes one request at a time for it, which goes on when the person who asked has left the page; these are free services, so a provider must go through it.

An administrator's save from a page that does not know the reading rows keeps them (`UpdateAdminRowConfigsAsync`).

Covers go through the resized artwork cache, so a catalogue's image host has to be in `ArtworkThumbnailService.AllowedRemoteHosts`; one that is missing shows a blank tile.

## What the library has

`IReadingDiscovery.FindLocalAsync` marks every title:

- `mediaItemId`: the book, or the comic series, in a library the profile can open;
- `otherEditionId`: the library has the book only as the other kind;
- `requestStatus`: someone asked for it and it has not arrived.

A title matches by its name and author (comics by the series name), because the sources share no ids with a library's files.

## Endpoints

- `GET /api/discovery/config`, `/rows/{provider}/{row}/items?page=`, `/details/{provider}/{type}/{id}`, `/actor/{provider}/{id}`: the film routes, with reading rows added. `actor` answers an author.
- `GET /api/discovery/search?q=&type=EBook|Audiobook|Comic`. Without `type` it searches films and shows only. A source that fails answers 502 with a `detail` people can read.
- `GET /api/requests/reading/match?type=&title=&author=`: the same title on the request server, for the Request button. 404 when that kind can't be requested.

LibriVox has no author ids, so an author's id is their name: always encode an id in an address.

## On the web

- `DiscoveryPage` shows a tab for each section that has rows (`utils/readingType.ts`) and no tabs with only one. The tab is `?kind=` and the search `?q=`, and the last tab is kept for the session (`discover_section`).
- A row of the server's own that is empty isn't shown: someone who has read nothing has no next book.
- `DiscoveryCard` draws every Discover title: square for audiobooks, the author under a book.
- `ReadingDetails` is the page of a title that isn't in the library, on `DetailHero`. Request asks `match` first and opens `RequestTitleModal`; with no match it offers the request server's own search.
- `readingPath` opens a held title: `/book/{id}`, or `/comic-series/{id}`.
- `ReadingSearchRows` adds the three kinds to the search page, each when its own answer arrives. The search box's drop-down stays with films and shows.
- The Setup Guide's Discover step counts and lists film rows only.
