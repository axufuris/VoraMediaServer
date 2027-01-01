# Book and comic requests

How Vora asks Chaptarr for e-books and audiobooks and Kapowarr for comics. Both are request providers like Radarr and Sonarr, with more to say than those need.

**Not offered yet.** The four classes carry `[NotOffered]`, so `PluginLoaderExtensions` skips them: they are on no admin page and nothing calls them. Take the attribute off when the request queue can use them (see *Still to do*).

## The pieces

| Class | Plugin id | What it is |
| --- | --- | --- |
| `ChaptarrRequestProvider` | `chaptarr_requester` | request type `Book`, usual port 8789 |
| `KapowarrRequestProvider` | `kapowarr_requester` | request type `Comic`, usual port 5656 |
| `ChaptarrCalendarProvider`, `KapowarrCalendarProvider` | `chaptarr_calendar`, `kapowarr_calendar` | the release calendar, from servers with *Use for Release Calendar* on |

`IReadingRequestProvider` extends `IRequestProvider`:

- `TestConnectionAsync`, and `GetChoicesAsync` (root folders and quality profiles, each with the formats it takes).
- `FindTitlesAsync`: titles to request, with the id to request them by.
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

## Still to do

Request buttons, the age check on what a restricted account may request, marking a request available when its book lands, the admin form for these settings, and the request types `Book` and `Comic` where the queue and calendar name types.
