# Favorites for books and comics

A profile marks books, audiobooks, comics, series and people. Live TV and radio favorites are a separate thing (`ProfileChannelFavorites`, [`iptv-and-dvr.md`](iptv-and-dvr.md)).

## Server

- One table, `ProfileFavorites`, with one of three ids set: `MediaItemId` (a title: a book, a comic series or a comic issue), `BookSeriesId` or `ActorId`. A check constraint keeps it to one, and each has its own unique index per profile.
- `GET /api/favorites` answers the ids in three lists: `titles`, `series`, `people`. `PUT` and `DELETE /api/favorites/{titles|series|people}/{id}` change one. Both can be sent twice.
- A profile can only mark what it can open (`IFavoriteRepository.CanOpenAsync`); anything else is a 404. A mark on something it can no longer open stays, and the lists below leave it out.
- `favorite=true` on the book and comic lists (titles, series, people) keeps only the marked ones, in the list's own sort.
- `FavoritesChanged` goes to the profile's sessions, only when something did change.
- Backed up with reading progress (`users.reading`). On restore a title is matched like any other, a series by its key and a person by name.

## In the web app

- `useFavorites(serverId)` holds the ids once per server and profile for every component that asks. A change shows at once and goes back if the server refuses it. On an older server `favorites` stays empty and nothing about favorites is drawn.
- A heart (`HeroFavorite`) sits on the page of a book, a comic series and an issue, and beside the heading of a book series or a person. Elsewhere it is an entry in the right-click menu (`menuFor`).
- The library's **Favorites** tab is `FavoriteBooks`: books, series, then people. A comic library's is `FavoriteComics`: series, issues, then creators.

## Tests

`PostgresFavoritesTests` covers access and the filters, `FavoritesRestoreTests` the backup, `useFavorites.test.tsx` the shared state.
