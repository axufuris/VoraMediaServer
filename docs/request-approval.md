# Request approval

Adding a title to a watchlist can send a request to Radarr or Sonarr. Whether it is sent at once or waits in the queue is decided by the server's **approval mode**, an account's override, and, in Conditional mode, a set of **rules** read against TMDB's details for the show.

## Modes

`ServerSettings.RequestApprovalMode` (`RequestApprovalMode`):

- **Disabled**: adding to a watchlist never makes a request, on any account.
- **Manual** (the default, so existing servers behave as before): every request waits.
- **Automatic**: every request is sent at once.
- **Conditional** (recommended): a request that passes every rule is sent; one failed rule holds it.

An account's `Users.RequestApproval` (`AccountRequestApproval`) is **ServerDefault** unless an admin picks Conditional, Manual or Automatic for it (`RequestApprovalManager.EffectiveMode`). A server set to Disabled wins over the account's own mode. An account without *Allow requesting media* never makes a request. Access templates carry the same field.

`AutoApproveRequests` was replaced: the migration turned `true` into `Automatic` and `false` into `ServerDefault`. View models still send `autoApproveRequests` (true for Automatic), and the access endpoints still take it from older clients (`AccountRequestApprovals.Resolve`: a `requestApproval` in the body wins).

## Rules

`RequestApprovalRules` (`Vora.Application/Requests/Approval/`), stored as JSON in `ServerSettings.RequestApprovalRules` (null = the recommended rules) and optionally per account in `Users.RequestApprovalRules` (null = the server's). The recommended values live in the class's defaults, and their one-line reasons in `RequestApprovalManager.RecommendedReasons`, so every client shows the same advice.

| Rule | Recommended |
| --- | --- |
| Approve movies automatically | on |
| Approve TV shows automatically | on |
| Approve e-books automatically | on |
| Approve audiobooks automatically | on |
| Approve comics automatically | off |
| Approve the next book in a series being read | on |
| Approve books by authors in the library | on |
| Approve more of a comic in the library (another run of a series by that name) | on |
| Most books and comics per account in 7 days | 10 (can be switched off) |
| Most missing episodes | 100 (can be switched off) |
| Most missing seasons | 10 (can be switched off) |
| Most episodes in a season | 40 (can be switched off) |
| Count specials (season 0) | off |
| Count episodes already downloaded | off: they are not counted as missing |
| Count episodes Sonarr is fetching | off: they are not counted as missing |
| Hold shows with incomplete TMDB details | on |
| Programme types needing approval | News, Talk Show, Video, Unknown |
| Genres needing approval | News (10763), Soap (10766), Talk (10767) |
| Statuses needing approval | none (advanced) |

The two *Approve* rules for a series and an author only matter while their format is switched off: they send the book anyway. The weekly limit holds a request whatever else it passes.

Limits range 1-10000; `Normalized()` clamps saved values and drops unknown types, genres and statuses (`RequestApprovalCatalog`).

## The decision

`RequestApprovalPolicy.Decide(mode, rules, title)` is pure; `RequestApprovalManager.DecideAsync` gathers its input:

- **Facts**: `IDiscoveryProvider.GetSeriesFactsAsync` (TMDB's `tv/{id}`: `type`, `status`, `genres`, `number_of_seasons`, `number_of_episodes`, `seasons[].episode_count`, cached 6 h). Fetched for shows in Manual and Conditional mode; in Manual they only record the show's size for the queue.
- **Holdings**: `IRequestProvider.GetSeasonHoldingsAsync` (Sonarr's episodes with files and its queue for the series), from enabled TV request servers, the default first. A show Sonarr doesn't have yet holds nothing.

What TMDB returns was checked on 2026-12-18 against 104 popular, top-rated and on-air shows: every one had `type`, `status`, `genres` and an `episode_count` for each season, and `number_of_seasons` always matched the seasons listed. `number_of_episodes` differed from the sum of the seasons on 28 of them, all long-running (soaps, talk and game shows), usually by a handful and usually below the sum, because the seasons already list announced episodes. So the size comes from the seasons, and the two episode totals are never compared.

- **Books and comics** (`ReadingApprovalFacts`, Conditional only): the titles the account asked for in the last 7 days, refused ones left out and both formats of a book counted once. When its format is switched off, the request server is asked about the book by its id, because the author and series an app sends with a request can't be trusted. The next book in a series is one the server places at most one after the last book of it in the library, in a series (same name and author) the profile has started or finished a book of. Chaptarr's place in a series is read from `seriesLabels`, else `seriesTitle` (`Name #3`, checked in its source); a book without one, or with a range such as `#1-3`, waits.

Missing episodes per season are its episodes, less those downloaded unless *Count episodes already downloaded* is on, less those queued unless *Count episodes Sonarr is fetching* is on. Every failed check adds a reason code and an English sentence:

`REQUESTS_DISABLED`, `MANUAL_APPROVAL_MODE`, `MOVIES_REQUIRE_APPROVAL`, `SHOWS_REQUIRE_APPROVAL`, `EBOOKS_REQUIRE_APPROVAL`, `AUDIOBOOKS_REQUIRE_APPROVAL`, `COMICS_REQUIRE_APPROVAL`, `WEEKLY_LIMIT_REACHED`, `COULD_NOT_SEND` (a book request the server refused, `docs/book-requests.md`), `METADATA_UNAVAILABLE` (no answer from TMDB), `METADATA_INCOMPLETE` (no type, status, genres, seasons or episode counts), `METADATA_INCONSISTENT` (`number_of_seasons` differs from the regular seasons listed), `SERIES_TYPE_REQUIRES_APPROVAL`, `GENRE_REQUIRES_APPROVAL`, `STATUS_REQUIRES_APPROVAL`, `EPISODE_LIMIT_EXCEEDED`, `SEASON_LIMIT_EXCEEDED`, `EPISODES_PER_SEASON_LIMIT_EXCEEDED`.

The decision is saved on the request (`MediaRequests.AutoApproved`, `ApprovalReasons`, `ApprovalNotes`, `MissingEpisodes`, `MissingSeasons`) and shown on the queue's pending cards. A request already held is decided again when another account asks for the same title; if that account passes, it is sent.

## API

- `POST /api/watchlist/toggle` answers `{ inWatchlist, request }`; `request` is `{ requestStatus, autoApproved }` when the addition made or joined a request. The viewer sees only "Awaiting administrator approval" or "Automatically approved", never the reasons.
- Admin, `/api/requests/approval`: `GET` (mode, rules, defaults, recommended values and reasons, the type/genre/status choices), `PUT` (`{ mode, rules }`), `GET`/`PUT /accounts/{userId}` (`{ customRules }`, null for the server's), `POST /check` (`{ externalId, type, providerId?, userId? }` → `{ requestStatus, autoApproved, reasons[], messages[], missingEpisodes, missingSeasons, mode }`, nothing saved).
- `MediaRequestVM` carries `autoApproved`, `approvalReasons`, `approvalMessages`, `missingEpisodes`, `missingSeasons`.

## Web

- **Requests → Approval Rules** (`/admin/requests/approval`, `RequestApprovalPage`): the mode as cards with a Recommended badge, the rules (`ApprovalRulesEditor`; status and counting switches under a collapsed Advanced), Apply recommended settings, Reset to defaults (Manual and the recommended rules), and *Try a title* (`ApprovalCheckPanel`), which runs `/check` without making a request.
- **Users & Access → account → Requests & AI**: the account's approval choice, and in Conditional its own rules (`AccountApprovalRules`).
- **Discovery details**: the toast after adding to the watchlist, and the Request pending / Requested chip.
