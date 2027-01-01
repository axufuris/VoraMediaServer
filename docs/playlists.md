# Playlists & smart playlists

Vora has two playlist kinds. Both are profile-scoped and typed by `PlaylistMediaType`.

## `PlaylistMediaType`

```
Mixed = 0   // any media type, manual only
Music = 1
Movies = 2
Shows = 3
Books = 4       // ebooks
Audiobooks = 5
Comics = 6
```

Both `Playlist` and `SmartPlaylist` carry this column. The frontend filters the Playlists page by tab using this value (tabs: `Movies & Shows` / `Music`, in that order, `Movies & Shows` first). `Mixed` playlists sit under `Movies & Shows`, which is the catch-all side of the split.

## Books, audiobooks and comics

The last three types are **reading playlists** (`PlaylistMediaTypes.IsReading`). Each holds only titles of its own type, so a book is never offered a `Mixed` playlist.

- **Released apps never hear of them**: every list, detail, copy and change leaves reading types out unless the request's `X-Vora-Capabilities` names `reading-playlists` (`PlaylistAccessFilter`).
- **Items** carry the whole title (`PlaylistItemVM.Book` / `.ComicIssue`), with its place, and only titles the profile can open. Smart playlists answer with `books` / `comicIssues`.
- **On the web** `ReadingPlaylistView` lists them in order with progress and a finished mark. **Start** / **Continue** opens the first unfinished title. **Mark all as unread** starts every title over, place included.
- **Audiobooks play as one queue** (`useListenThrough`): the chosen book, then the unfinished ones after it, each from its own place. `PlayerContext` moves on when a book ends, never shuffles books, and stops when the sleep timer is set to the end of the chapter.
- **Ebooks and comics carry the playlist in the address** (`?playlist=`, `useNextInPlaylist`), so the end of one offers the next unfinished title in the playlist instead of the next issue in the series.
- **A story arc becomes a comic playlist** with **Save as playlist** on its page in the comic library, in the arc's reading order.
- **Collections** refuse reading types for their smart rules.
- The Books, Audiobooks and Comics pills and choices show once the server has such a library, or a playlist of that type exists (`offeredReadingTypes`).

## Manual playlist (`Playlist`)

User-curated, ordered list of `MediaItem`s via `PlaylistItem` rows (`PlaylistItemId`, `Order`). The TPH join means a single playlist *can* hold tracks + movies + episodes, but in practice the `MediaType` is set at creation and the UI primarily adds matching items.

- Entity: `Vora.Domain/Entities/Playlists/Playlist.cs`
- Repo: `PlaylistRepository.cs` — recognizes `Track` items and uses album artwork as the fallback poster when projecting `PlaylistItemVM`.
- Manager: `IPlaylistManager` — `CreatePlaylistAsync` takes a `PlaylistMediaType`.
- Endpoint: `/api/playlists`.

### Cover and page layout

- **Cover**: `Playlist.ImageUrl`, uploaded by the owner via `POST /api/playlists/{id}/image` (PNG/JPEG/WebP ≤ 10 MB, saved by `PlaylistImageStore` beside the other custom artwork) and cleared by `DELETE /api/playlists/{id}/image`. Null means a mosaic: `PlaylistSummaryVM.PosterUrls` is up to four **different** item images in playlist order (the setter drops repeats). A copy shares its source's file, so a file is only deleted once no playlist points at it.
- **Layout**: a playlist that is `Music`, or holds only tracks, renders `MusicPlaylistView` — square cover, the playlist's name as the title, Play / Shuffle, a numbered list that plays from the clicked song. No watched checkmarks, Unwatch All or View Details. Everything else keeps the film layout built around a selected item (View Details removed there too).
- **Music playlists are play queues, not watch lists.** A song never has a played state in a playlist: the details API sends `isPlayed: false` and `resumePositionSeconds: 0` for every track (films and episodes keep theirs), and no client shows checks, progress, unplayed counts or resume for songs. Play starts at the top or at the tapped song, never mid-song or at the first "unplayed" song. Plays still go to listening history, play counts and scrobbling, which smart playlists use (`PlayCount`, `LastPlayedAt`).
- **Queue actions**: **Play next** / **Add to queue** for the whole playlist (header) and for one song (the row's ⋯ menu) insert into the player's queue without replacing it (`playNext` / `addToQueue`). The full-screen player's queue panel has **Save as playlist**, which calls `POST /api/playlists` with `mediaType: "Music"` and `mediaItemIds` (queue order; non-song items skipped; ids the server doesn't know are dropped via `CreatePlaylistWithItemsAsync`).
- **Adding songs**: `AddToPlaylistButton` on every track row opens `AddToPlaylistModal` with `kind` (`music` → Music/Mixed playlists; `video` → Movies/Shows/Mixed; `books`, `audiobooks` and `comics` → their own type only), which can also create a new playlist with the item already in it.

## Smart playlist (`SmartPlaylist`)

Rule-driven, evaluated live on view. No `PlaylistItem` rows — items are computed each time `/api/smart-playlists/{id}/items` is called.

- Entity: `Vora.Domain/Entities/Playlists/SmartPlaylist.cs`
- Rule types: `Vora.Application/Media/SmartPlaylists/SmartPlaylistRules.cs`
- Repo / evaluator / manager: `Vora.Application/Media/SmartPlaylists/` + `Vora.Infrastructure/Persistence/Repositories/SmartPlaylist*.cs`
- Endpoints: `/api/smart-playlists` + `/{id}/items` + `/preview`

### Rule tree

Stored as JSON in `SmartPlaylist.RulesJson`:

```json
{
  "match": "All",                    // or "Any"
  "rules": [
    { "field": "Genre", "operator": "Contains", "value": "rock" },
    { "field": "PlayCount", "operator": "GreaterThan", "value": "10" }
  ],
  "groups": [
    {
      "match": "Any",
      "rules": [
        { "field": "Year", "operator": "Between", "value": "1990", "secondValue": "1999" }
      ]
    }
  ]
}
```

Nested groups are supported. The evaluator combines predicates with `AndAlso` / `OrElse` per `match`.

### Evaluator architecture

`SmartPlaylistEvaluator` dispatches by `MediaType`:

- **Music** — projects `Tracks` joined with `Album`/`Artist` into a flat `MusicRow` with profile-scoped subqueries for `PlayCount`, `LastPlayedAt`, `Liked`.
- **Movies** — projects `Movies` into `VideoRow` with subquery for `IsWatched` (`UserMediaStates`).
- **Shows** — projects `Episodes` joined with `Season.TvShow` into `VideoRow`.

For each rule, an `Expression<Func<TRow, bool>>` predicate is built dynamically (`System.Linq.Expressions`) per the field's kind (`string` / `int` / `decimal` / `date` / `bool` / `guid` / `StringCollection`). Predicates compose via a `ParameterExpression` rewriter so EF Core sees a single tree.

After filtering + sorting + limit, the evaluator returns track/movie/episode IDs, then re-fetches the full entities with their navigation includes.

### Fields available per type

| Field | Music | Movies | Shows |
| --- | :---: | :---: | :---: |
| `Title` | ✓ | ✓ | ✓ (episode title) |
| `Artist`, `AlbumTitle`, `AlbumArtist`, `IsCompilation`, `TrackNumber`, `DiscNumber`, `Liked`, `PlayCount` | ✓ | | |
| `ShowTitle`, `SeasonNumber`, `EpisodeNumber` | | | ✓ |
| `Genre` | ✓ (album.genre) | ✓ (any-of media genres) | ✓ (any-of show genres) |
| `Network` | | | ✓ (any-of the show's networks, by name) |
| `ContentRating`, `DateAdded`, `LastPlayedAt`, `DurationSeconds`, `LibraryId` | ✓ | ✓ | ✓ |
| `Year` | ✓ | ✓ | ✓ (release year) |
| `ReleaseYear` | | ✓ | ✓ |
| `IsWatched`, `Rating` | | ✓ | ✓ |

Reading playlists (`SmartPlaylistEvaluator.Reading.cs`):

| Field | Books | Audiobooks | Comics |
| --- | :---: | :---: | :---: |
| `Title`, `Author`, `Series`, `SeriesNumber`, `Publisher`, `ContentRating`, `Year`, `PageCount`, `MyRating`, `AudienceRating`, `DateAdded`, `LibraryId` | ✓ | ✓ | ✓ |
| `IsFinished`, `InProgress`, `IsFavorite`, `PlayCount` (times finished), `LastPlayedAt` (last opened) | ✓ | ✓ | ✓ |
| `Genre`, `Narrator`, `Language`, `DurationSeconds` | ✓ | ✓ | |
| `StoryArc`, `Character` | | | ✓ |

### Operators

`Equals`, `NotEquals`, `Contains`, `NotContains`, `StartsWith`, `EndsWith`, `GreaterThan`, `LessThan`, `Between`, `InLastDays`, `NotInLastDays`, `IsNull`, `IsNotNull`.

A field holding several values (`Genre` on films and shows, `Network`) matches `Equals`, `Contains`, `StartsWith`, `EndsWith` and `IsNotNull` when any of its values does, and `NotEquals`, `NotContains` and `IsNull` when none does: "Genre does not contain Horror" leaves out every title with Horror among its genres, and a film, which has no network, matches "Network is empty". Before #452 the three negative operators were dropped on these fields, so the rule matched everything.

Field-kind metadata in `SmartPlaylistEditorModal.tsx` controls which operators appear for each field. The same restriction is enforced on the backend via the evaluator (unsupported operator → predicate returns `null` → rule is ignored).

### Items endpoint shape

`GET /api/smart-playlists/{id}/items` returns a discriminated payload:

```ts
{ mediaType: 'Music' | 'Movies' | 'Shows',
  tracks?: ArtistTrackVM[],
  movies?: SmartPlaylistMovieVM[],
  episodes?: SmartPlaylistEpisodeVM[] }
```

The frontend detail page renders three different views depending on `mediaType`: a track table (with the music player flow), a poster grid for movies, or an episode list. Clicking a movie/episode navigates to the media detail page (existing playback path); clicking a track queues the whole list via the music player. In the Music tab these pages are hosted in place and a music playlist never leaves `/music` (`docs/music-and-audio.md`, Music page).

## Playlists page UX

`/playlists`:

- A type filter (`Movies & Shows` / `Music` pills) on the left of the **+ New** row, above the Yours / Shared tabs. It opens on `Movies & Shows` and keeps a pick for the browser session only, in `sessionStorage` (`playlists_active_tab`, as the Home tabs keep theirs), so Back from a music playlist returns to Music while a new visit starts on Movies & Shows. A host that is already scoped passes `lockedType` (the Music page uses `lockedType="music"`), which hides the filter.
- Generated mixes are not playlists and never show here. The Home **For You** tab lists the Made for You mixes (daily and Discover) after its recommendations, in the same `MadeForYouRow` the Music page uses (`pages/Client/Audio/Music/MixRow.tsx`: square `xs` `MediaCard`s in a `MediaRow`), and opens one on the Music page (`/music?mix=<id>`). Release Radar and Moods stay on the Music page.
- A single **+ New** button opens a two-step chooser:
  1. Pick type (Music / Movies / Shows / Mixed, and Books / Audiobooks / Comics where offered).
  2. Pick kind (Manual / Smart). `Mixed` disables Smart (smart playlists need a single type).
- Smart playlists render as tiles with type-colored gradients (fuchsia / sky / amber) and a type badge.
- Manual playlist tiles show the type in the subtitle (`"5 Items · Music"`).

Legacy playlists from before the typed-playlist work default to `Mixed` and appear under `Movies & Shows`. There's no auto-backfill — users re-categorize by deleting + recreating, or via a (not-yet-built) "Change Type" action on the detail page.

## Adding a new field or operator

1. Add the value to `SmartPlaylistField` or `SmartPlaylistOperator` in `Vora.Application/Media/SmartPlaylists/SmartPlaylistRules.cs`.
2. Wire the field into the relevant accessor in `SmartPlaylistEvaluator.cs` (`MusicFieldAccessor` / `VideoFieldAccessor`).
3. If the operator is new, add a case to `BuildStringRule` / `BuildIntRule` / etc.
4. Add the field to `FIELDS_BY_TYPE` in `SmartPlaylistEditorModal.tsx` so it shows up in the dropdown for the right media type(s).

The TypeScript `SmartPlaylistField` and `SmartPlaylistOperator` string unions in `smartPlaylistService.ts` also need the new value.
