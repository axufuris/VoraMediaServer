# Book and comic requests

How Vora asks Chaptarr for e-books and audiobooks and Kapowarr for comics. Both are request providers like Radarr and Sonarr, with more to say than those need.

A book is asked for by title. A comic is asked for by *run*: one Comic Vine volume, such as the 2016 series and not the 2020 one.

## The queue

- **Types.** A request is an `EBook`, an `Audiobook` or a `Comic` (`RequestTypes`). A Chaptarr server can be set up for both formats (`Book`) or for one; a server for exactly the asked type is chosen before a `Book` one.
- **What can be asked for** (`ReadingRequestManager`): a type with a default request server that is on and a library of that type on this server. An account or profile limited by age ratings or to some libraries (`ReadingRequestLimits`) can request none of them, because the apps give no rating to judge by. `GET /api/requests/reading/types`, `GET /search?type=&q=` and `POST` answer 404 to anyone who may not.
- **Both formats.** With `letPersonChoose` on, a person may ask for both (when both libraries are there) and gets only what they picked. An open request for both counts as the request for either format. Off, the two *adds* settings decide. The author and the choice are kept in `MediaRequests.DetailsJson` (`ReadingRequestDetails`).
- **Sending.** A request that couldn't be sent waits with the reason `COULD_NOT_SEND` and the app's own words, and admins get a notice. `PUT /api/requests/{id}/approve` answers 400 with `{ message }`. `GET /api/requests/{id}/progress` asks the app how far it has got; for both formats it answers with the one furthest behind, which is also how a format the app refused shows up.
- **Arrival.** `AudiobookScanManager` and `EbookScanManager` tell `IBookArrivals.ArrivedAsync` which books a scan added or changed. `RequestedBook` matches by ASIN or Open Library id, else by title **and** an author; a request for both formats is done when both are there. `ComicScanManager` tells it too: a comic request is done when the first issue of that run is in a library. `RequestedComic` matches the run's Comic Vine id, and a run without one by series name **and** start year. The hourly reconcile catches an id filled in after the scan.

## Single missing issues

`GET /api/requests/reading/missing-issues?runId=` lists the issues of a comic run that aren't in the library, for a profile that may request comics (404 for anyone else). The web's series page asks for it once the page is drawn, and shows the *Missing from this series* row when there are some.

- **Where the list comes from** (`ComicIssueListings`): Kapowarr's own copy of the run when it has one; otherwise the source the library matched the run to (Metron or Comic Vine), kept 12 hours. With neither there is no row, never an error.
- **Which run**: its Comic Vine id, else the one title Kapowarr finds with that series name **and** start year. Two such titles are not guessed between.
- **What is left out**: an issue on the shelf, one file holding several issues included (`ComicIssueNumbers`), and one Kapowarr already has the file of. One Kapowarr is already looking for shows as requested. Numbers are compared as the scan writes them, so `001` is `1`.
- **The request** is a `Comic` whose `ExternalId` is the run's id, `#` and the number (`18166#3`, `ComicIssueRequest`), titled `Harbor Watch #3`, sent to the same `POST /api/requests/reading`. Each issue is a request of its own, apart from one for the whole run. It doesn't put the series on the watchlist, and it is done when that issue is in a library. Kapowarr adds the run with nothing monitored if it lacks it, then monitors and searches for that issue alone.

## On the web

`pages/Client/Discovery/BookRequestsPage.tsx` at `/discovery/books`, opened by *Request a book* on Discover when something can be requested. The queue card shows the author, the formats and the progress; the server form is `components/Admin/Settings/ReadingServerFields.tsx`. On the calendar a book stays on the day it names, whatever the viewer's time zone. It opens when it is in the library; otherwise, and on a right-click or long press, its menu offers *Want to Read* or *Want to Listen*; for a comic issue that is its series.

## What a profile follows on the calendar

`GET /api/calendar` sends `isFollowed` on every entry, for *Only what I follow*. `CalendarFollows` sets it for the asking profile: a title on its own watchlist (`isWatchlisted` on a film or episode is anyone's), a show it has watched some of, a book of a series it has started or marked as a favorite (the series as Chaptarr names it, with a shared author) or by a favorite author, or an issue of a comic series it has started, wants or marked (by Comic Vine id). `bookSeriesId` is the book's series when the library has it, so an entry can offer *Add series to favorites*; for a comic that is `libraryItemId`. A series the library doesn't have can't be a favorite. It also links a coming book to the copy on the shelf in the same format, and sets a book's and a comic issue's `isWatchlisted` for this profile alone.

## The pieces

| Class | Plugin id | What it is |
| --- | --- | --- |
| `ChaptarrRequestProvider` | `chaptarr_requester` | request types `Book`, `EBook` and `Audiobook`, usual port 8789 |
| `KapowarrRequestProvider` | `kapowarr_requester` | request type `Comic`, usual port 5656 |
| `ChaptarrCalendarProvider`, `KapowarrCalendarProvider` | `chaptarr_calendar`, `kapowarr_calendar` | the release calendar, from servers with *Use for Release Calendar* on |

`IReadingRequestProvider` extends `IRequestProvider`:

- `TestConnectionAsync`, and `GetChoicesAsync` (root folders and quality profiles, each with the formats it takes).
- `FindTitlesAsync`: titles to request, with the id to request them by.
- `GetIssuesAsync`: the issues of a run the app already has; `NotFound` when it lacks the run.
- `RequestAsync`: one `RequestPartResult` for each format or issue, accepted or with a `RequestProblem` and a sentence to show.
- `GetStateAsync`: one `RequestPartState` for each, from `NotRequested` through `Requested`, `Searching`, `Downloading` and `Importing` to `Available`, or `NeedsAttention`.
- `GetUpcomingAsync`: dated releases for the calendar.

`RequestServerHttp` sends every call. It follows no redirects, because a redirect would carry the key to another address, and never repeats a call, because a repeated add is a second request. An answer that fails is a `RequestProblem`, never an empty list, so a server that is off is not read as *doesn't have it*. Messages and logs never hold the address's query or the key.

The older `SubmitRequestAsync` and `HasTitleAsync` work through the same code. `SubmitRequestAsync` carries no format, so it asks for the e-book; call `RequestAsync` to choose.

## Settings

Kept in the request server's `ProviderSettingsJson`; no new column is needed.

| Chaptarr | Default |
| --- | --- |
| `ebookRootFolderPath`, `audiobookRootFolderPath` | Chaptarr's own default folder for the format |
| `ebookQualityProfileId`, `audiobookQualityProfileId` | the root folder's, sent along because Chaptarr refuses a new author without one |
| `ebookRequestAddsAudiobook`, `audiobookRequestAddsEbook` | `false` |
| `letPersonChoose` (a person picks one format or both) | `false` |
| `monitorNewBooks` (the author's later books) | `false` |
| `searchOnAdd` | `true` |

`qualityProfileId`, which the queue adds when an admin picks a profile on approval, is used only for the format that profile belongs to. `ReadingRequest.OnlyTheseFormats` is a person's own choice and is not widened by the two *adds* settings.

| Kapowarr | Default |
| --- | --- |
| `rootFolderId` | the only root folder; with several, the request answers `NotSetUp` |
| `monitorNewIssues` | `true`; never for a collected edition |
| `searchOnAdd` | `true` |

## Chaptarr's API

Read from its source (`Chaptarr/chaptarr`, develop `72b7a4a`, release 0.9.1002), its `openapi.json` and `API_IDENTITY_AND_LIFECYCLE.md` on 2026-12-31.

- Readarr's v1 API: `/api/v1/…`, key in the `X-Api-Key` header.
- **One Chaptarr takes both formats.** Each book has a row for each format, and `POST /book?mediaType=ebook|audiobook` adds one. A single call can add both only when the author carries settings for both sides, so Vora sends one call for each format and gets an answer for each.
- Ids need a prefix: `hc:` (Hardcover), `gr:` (a Goodreads work), `ol:`, `gb:`, `az:`. A bare number is refused, and Chaptarr's own row numbers can change, so Vora keeps only prefixed ids.
- `GET /book/lookup?term=` takes words or an id. Local rows have an `id` above 0. The author's other books are local rows too, so only `monitored` or `hasFiles` means requested.
- Adding posts the looked-up book back with `monitored`, `addOptions.searchForNewBook` and the author's settings for that format. `author.addOptions.monitor: none` leaves the author's other books alone. An author already there keeps their settings.
- `201` is added. `202` is accepted: the author is still being fetched, and `GET /pendingauthorimport` lists the wanted ids. `409` is several matches, `422` is refused for good, `503` is try later.
- Progress: `GET /queue/details?bookIds=`. Upcoming books: `GET /calendar`.

## Kapowarr's API

Read from its source (`Casvt/Kapowarr`, main `c191dda`, the same code as V1.3.2) on 2026-12-31. Its API page says only *Coming Soon*, so nothing promises these calls will stay.

- `/api/…`, answers wrapped in `{ error, result }`. **The key is accepted only as `api_key` in the query or a form**, not in a header.
- A series is a *volume*, known by its Comic Vine id. `GET /volumes?query=cv:{id}` searches its own library; `GET /volumes/search` asks Comic Vine with Kapowarr's own key and limit (error 509).
- There are no quality profiles.
- A whole run: `POST /volumes` with `monitoring_scheme: all`. Chosen issues: added with `none`, then each issue is monitored (`PUT /issues/{id}`) and searched for (`POST /system/tasks`, `auto_search_issue`). `special_version: auto` lets Kapowarr work out what kind of book it is; leaving it out means *normal*.
- Kapowarr never searches for a paused volume. Chosen issues of one turn the volume on with everything else unmonitored.
- `GET /activity/queue` lists downloads by volume, and by issue only when that issue was searched for alone. A pack for the whole volume doesn't change a chosen issue's state.
- **No calendar and no webhook.** Upcoming issues come from reading every monitored volume, four at a time, kept for an hour (five minutes if some didn't answer). The dates are cover or store dates, whichever Kapowarr is set to, and the API doesn't say which.

## Not confirmed

Everything above was read, not run: the tests answer from made-up servers in `tests/Vora.Application.Tests/Plugins/RequestServers/`. Neither app has been called for real.

Since then the whole path (search, request, approve, refusal, progress, arrival) was tried in a browser on a throwaway server against a stand-in Chaptarr.

## Still to do

- Comics: the path from search to arrival has only been tried against made-up servers.
- The search and request page on the phone and TV apps, and the book types on their calendars. An app that shows them sends `reading-calendar` in `X-Vora-Capabilities`.
