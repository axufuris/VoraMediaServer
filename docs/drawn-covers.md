# Drawn covers

A book, audiobook, comic series or comic issue without a cover gets one that the server draws: its title, its author (an issue shows its series and number), and a picture for its kind. Every app gets it as an ordinary cover address, so none of them has to know about it.

## Never stored

`MediaItem.PosterUrl` stays null. The address is made when a list is read:

```csharp
CoverUrl = b.PosterUrl ?? DrawnCoverAddress.For(b.Id, b.Title)
```

So a cover from the file, a provider or an admin replaces it the moment it is saved, and everything that asks "has this book a cover?" (the scan, Fix match, Refresh details) still looks at `PosterUrl`. A watchlist entry never saves a drawn address either.

**A new list of books or comics needs the same fallback**, in its last `Select`, where EF runs the call itself. Inside a subquery that SQL has to run, build the address from `DrawnCoverAddress.Prefix`, the id and `Extension`, as `PlaylistRepository` does for the pictures on a playlist's tile; the version is optional.

A cover the spoiler guard hides (`docs/reading-up-next.md`) stays empty: `HideAsync` runs on the finished list, after the fallback.

## The address

`/api/artwork/vora/drawn/{id}.jpg?v={version}`

- It starts like a [Vora poster](vora-posters.md) because the released apps already send those through `/api/artwork/thumb`.
- It holds the title's id, never its words, so nobody can have the server draw a text of their own. An id that is not a book or comic answers 404.
- The version is a hash of the title. The author is not in it, so clients keep the picture for a day, not forever.
- It needs no sign-in, like every other picture.

## Drawing

`DrawnCovers` reads what the cover says, `DrawnCoverArtist` draws it, and `ArtworkThumbnailService` keeps the result in its cache at each size asked for. The cache is keyed by the words and `DrawnCover.DesignVersion`, so a corrected author gives a new picture. **Raise `DesignVersion` when the design changes.**

| Kind | Size | Picture |
|---|---|---|
| E-book | 800 x 1200 | fanned pages |
| Audiobook | 800 x 800 | a sound wave |
| Comic | 800 x 1200 | a burst on dots |

- The color comes from the author (the title when there is none), so an author's books belong together. The same title is always drawn the same.
- The title starts large and shrinks until it fits without breaking a word. A title that is still too long ends in an ellipsis.
- The web leaves drawn covers out of the collage behind a library's heading (`isDrawnCover`).

## Fonts

Titles are set in Literata, the reader's own font (SIL OFL 1.1, its licence is beside the files in `Assets/Fonts`). ImageSharp can't read every letter of the variable font, so the files are one fixed weight cut from the reader's copies with `tools/build-cover-fonts.py` (Python with `fonttools` and `brotli`).

Literata has Latin, Greek and Cyrillic letters. Other alphabets use a font of the machine: the Docker image has DejaVu, which adds Arabic and some others, and Windows has fonts for nearly all. **A title no font can write, such as a Japanese one in Docker, gets the picture without words**, never empty boxes.

## Combined covers

A series of books, a story arc and a character have no cover of their own, so the server combines the covers of their titles into one picture (`Vora.Application/Artwork/Collages`).

`CoverCollageAddress.For(covers)` decides what is shown:

| Covers | Result |
|---|---|
| 0 | null; the list falls back (a book series to a drawn cover, a comic topic to the app's own empty tile) |
| 1 | that cover's own address |
| 2 or 3 | covers lying over each other, the first on top, on a dark blurred copy of the first |
| 4 or more | the first four as a grid |

The address is `/api/artwork/vora/collage/{id}-{id}.jpg?v={version}`. It holds the ids of the titles shown, so **the list that makes it decides what a viewer sees**: give it only titles the viewer may open and that `SpoilerGuard.FindHiddenAsync` leaves visible. The released apps resize it like any Vora poster. The picture is square when every title is an audiobook, otherwise 2:3.

`ArtworkThumbnailService` draws it from the covers' own cached thumbnails and keeps it under a key made of those covers, so a changed cover gives a new picture and a cover that can't be read is left out until it can. **Raise `CoverCollage.DesignVersion` when the design changes.**

Which covers are used:

- **Book series:** the first four in series order.
- **Story arc:** the first four in the arc's reading order.
- **Character or team:** four of its issues in an order mixed from both ids, so the characters of one series don't all look the same but each always looks the same.
- **Comic creator** (a circle): one cover, from an issue they drew the cover of when there is one.

A picture of the topic or person itself always wins. Combined covers use only covers from the viewer's own library, never a picture from an online source.
