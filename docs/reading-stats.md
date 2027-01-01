# Reading stats

`/reading-stats`, opened from the three reading and listening history pages. One profile's finished e-books, audiobooks and comics. Code: `Vora.Application/Books/Stats`, `ReadingStatsRepository`, `ReadingStatsPage`, `components/ReadingStats`.

## The answer

`GET /api/books/stats?year=2026&timeZone=America/Chicago`, always for the profile that is signed in.

- `year` left out is all time. `periods` is then one row per year, gaps included, and otherwise always twelve months.
- `years` lists the years with something finished, newest first, whatever `year` was asked for.
- `timeZone` is the viewer's own, so a book finished late on New Year's Eve stays in the old year. An unknown one falls back to the server's schedule time zone.
- `books`, `audiobooks`, `comics`, `audiobookSeconds` (the whole length of each finished audiobook), `pages` (e-books and comics whose page count is known).
- `authors` and `genres` (books only) and `comicSeries`: the five with the most titles.
- `titles`: the latest 60, `totalTitles` counts all.

## What counts

- One `ReadingHistory` row with a `FinishedAt` is one title. Reading it again later counts again.
- Removing an entry from the history takes it out of the stats.
- A title the profile can't open, or one that is missing, is not counted (`MediaAccessRules.Openable`).
- Two editions of one work finished within a day of each other are one read, the edition that got furthest.
- A title marked as read that was never opened has no history, so no date. `withoutDate` counts those, and the page says so under the numbers.
- Dates brought in by an import count as any other.

There is no reading time for e-books and comics: Vora does not record it.

## On the web

With no `?year=`, the page shows this year, or the latest year with a finished title while this year has none. The bars are one colour for all three kinds, because the accent comes from the client template; each bar's tooltip and screen reader text has the split.

## Tests

`ReadingStatsTests` (counting, time zones), `PostgresReadingStatsTests` (the queries and access), `ReadingStatsEndpointTests`, `ReadingStatsPage.test.tsx`.
