# Users & Access

The admin page for accounts: who has one, what each can reach (by hand or through an access template), and how new people sign up. It is built to stay usable on a server with dozens of accounts. Registration modes, invitations and admin-created accounts are in `docs/auth-and-devices.md`; tokens and security stamps in `docs/auth-tokens.md`.

## The page

`pages/Admin/UserManagementPage.tsx`, at `/admin/users/:tab` (and the `server/:serverId` mirror). The tab is in the address, like every page with tabs; the bare path and an unknown tab open **Accounts**.

- **Accounts**: `AccountsTable`. Search matches every word against the account's name, email and profile names. Filters: role (admins / not), status (on / turned off), a library the account can see (an account with every library matches any), its template (one template, or no template: members with access of their own), and how it signs in (`Password`, each provider by name, or not signed in yet). Sort by name, last active or email. The filtering and sorting are plain functions in `accountFilters.ts`, tested on their own.
- Columns: a checkbox, the account (Admin, Off and You badges), access (the account's template, `Own access` or `Full access` for an admin, once the server has a template; then `All libraries` or `n of m`, the names in the tooltip), features beyond libraries (Live TV, DVR, Requests, AI, Podcast feeds, and No Discover / No calendar / No subtitle downloads for an account that lost them; `featureLabels`), profile count, sign-in methods, and last active.
- **Last active** is `UserVM.LastActiveAt`: the latest `ClientDevices.LastConnectedAt` among devices whose `LastUserId` is the account, read in one grouped query by `UserRepository.GetAllProjectedUsersAsync`. Shown as a day (`Today`, `3 days ago`, `Never`), the time in the tooltip.
- Ticking rows shows a bar with **Apply template…** (once the server has a template; admins are left out), **Turn off**, **Turn on**, **Delete** and **Clear selection**. Each action asks first (danger tone), runs one request per account, reloads, and lists any account that failed with the server's reason. Turn off only sends the accounts that are on, Turn on only those that are off. The admin's own account can't be ticked.
- **Access templates**: `AccessTemplatesPanel`, below.
- **Sign-up & invitations**: `SignUpCard` (the registration mode, the action that fits it, and what new accounts get, `newAccountsLine`) above `InvitationsPanel` (outstanding email invitations with their template, **Extend** to give one more time (an expiry 1 to 60 days from now, the same link), revoke, and **New invitation** with its own expiry and template). An invitation sent from the card refreshes the list. `/admin/invitations` redirects here; the old Email Invitations page and its sidebar entry are gone, and the Users & Access entry carries their search words.

## The account panel

Clicking a row (or its name) opens `AccountPanel`, a panel at the right (full width on a phone) that keeps the table in view. Escape closes it unless a window opened from it is up. Its tabs:

- **Access**: the account's template with **Put on a template…** / **Move to another template…**, a summary of its access, and **Edit access** opening `UserAccessModal`, which warns that saving takes the account off its template.
- **Profiles**: each profile with **Client settings**, **Showtimes** (`ShowtimesLocationModal`) and **Clear history**.
- **Devices**: the devices whose `LastUserId` is the account, newest first, with a link to Devices to block or rename one.
- **Account**: set a new password, email a reset link, turn the account off or on, delete it. The admin's own account gets the first two only.

## Access templates

A template is a named set of access: the same fields an account has (libraries, channel lists, requests and how they are approved (`RequestApproval`, `docs/request-approval.md`), AI recommendations, DVR and its quota, pausing live TV, own podcast feeds, Discover, the release calendar and subtitle downloads), held in `AccessTemplates` (`Vora.Domain/Entities/Users/AccessTemplate.cs`, `AccessTemplateManager`, `AccessTemplateRepository`). Names are unique without regard to case (100 characters; description 500). At most one is the **default** (a unique index filtered on `IsDefault`); making one the default clears the others.

- **New accounts.** Every new account (open sign-up, PIN, an email invitation, Add user, a first sign-in through a provider) goes through `AuthManager.AddNewUserAsync`, which takes `IAccessTemplateManager.ForNewAccountAsync(chosen)`: the template picked on Add user or saved on the invitation (`InvitationTickets.AccessTemplateId`) if it still exists, else the default, else none, which leaves the old defaults (every library and channel list, nothing else). Admin accounts never take one.
- **On a template.** `Users.AccessTemplateId` records the template an account follows. Applying a template copies its access into the account and sets the id. Saving a template whose **access** changed copies it again into every non-admin account on it; a rename, a description or making it the default changes no account, so nobody's tokens are touched. Editing an account's access by hand (`UserManager.UpdateUserAccessAsync`) clears the id: the account has access of its own from then on.
- **Applying** rotates each account's security stamp and sends `UserAccessUpdated`, like a hand edit, so signed-in devices refresh and pick up the change straight away.
- **Deleting** a template leaves its accounts with the access they have (both foreign keys are `ON DELETE SET NULL`); invitations saved with it fall back to the default.
- Removing a library or IPTV playlist takes it out of every template's list too (`AccessLists`), as for accounts and profiles.

AdminOnly routes on `/api/access-templates` (`AccessTemplateEndpoints`):

| Route | Does | Answers |
|-------|------|---------|
| `GET /` | Every template, the default first, with `accountCount` (non-admin accounts on it). | 200 |
| `POST /` / `PUT /{id}` | Saves a template (`SaveAccessTemplateRequest`). Lists are cleared when "all" is set. | 200; 400 *Template not saved* with a detail; 409 *Name in use*; 404 |
| `DELETE /{id}` | Deletes it. | 204; 404 |
| `POST /{id}/apply` `{ userIds }` | Puts the accounts on the template. | 200 `{ applied, skippedAdmins, notFound }`; 404 |

`POST /api/users` and `POST /api/auth/invitations` take an optional `accessTemplateId`. The web's pickers (`TemplatePicker` on Add user, the sign-up card and New invitation) start on the default and offer "no template" only while there is no default, since the server falls back to the default. Templates are backed up with **User Accounts & Profiles** (`users.profiles/access-templates.json`, library ids remapped like accounts'); restoring an older backup without the file leaves the server's templates alone, and an account pointing at a template not in the table is taken off it, keeping its access.

Folded into `ChangesSinceInitial` (`docs/database.md`): existing accounts start on no template, so nobody's access changes.

## Account actions (`IAccountAdminManager`)

`Vora.Application/Users/AccountAdminManager.cs`, behind AdminOnly routes on `/api/users/{userId}`:

| Route | Does | Answers |
|-------|------|---------|
| `POST /disable` | Sets `Users.DisabledAt`, rotates the security stamp, revokes every refresh token, sends `UserAccessUpdated`. Nothing if already off. | 204; 400 *Not your own account*; 404 |
| `POST /enable` | Clears `DisabledAt`, rotates the stamp, sends `UserAccessUpdated`. | 204; 400 *Not your own account*; 404 |
| `DELETE /` | Deletes the account (every foreign key to `Users` cascades: profiles, history, ratings, playlists, devices, identities), then its profile pictures. | 204; 400 *Not your own account*; 404 |
| `PUT /password` `{ newPassword }` | Sets the password (8 characters or more), sets `HasPassword`, rotates the stamp, revokes refresh tokens: signed out everywhere. | 204; 400 *Password too short*; 404 |
| `POST /password-reset-email` | Sends the normal reset email (`IAuthManager.RequestPasswordResetAsync`) to the account's address. | 204; 409 *Email is off*; 404 |

## What a restricted account sees

An account limited to some libraries or ratings sees only titles it can open, wherever a title turns up. One rule decides: `MediaAccessRules.Visible`, built from the token's claims as a `MediaAccessFilter` (`GetMediaAccessFilter`). It is the same rule as `ApplyAccessFilters`, which now calls it. Every caller left with no filter (`MediaAccessFilter.Everything`) behaves as before.

**Unrated** means no rating, or a label that says there is none: NR, Not Rated, Unrated or UR, in any case (`ContentRatingLabels`). Block unrated content hides all of them. A ratings allowlist never lets a labelled one through, since its choices never include those labels, while a title with no rating at all is hidden only by Block unrated content; a season or episode without a rating of its own takes its season's, then its show's. The guide (`IptvEpgService.IsProgramAllowed`) and the release calendar read unrated the same way.

- **Collections** list, count and open only the titles the account can open (`CollectionSummaryVM.StandardProjectionFor`, `LibraryProjectionFor`, `CollectionDetailsVM.ProjectionFor` with the filter). A collection with nothing it can open is left out of the lists and collection search, and opening one answers not found.
- **Discover** rows, details, actor pages and search say *in your library*, and carry a `mediaItemId`, only for a copy it can open (the external-id lookups take the filter). A request marked Available counts only when it can open the title.
- **Request marks** (requested, pending, available) go only to an account that can request: its `CanRequestMedia` is on and the approval mode isn't Disabled (`IRequestManager.CanRequestAsync`; an admin always sees them). Discover, the watchlist and `GET /api/requests/status` all follow it. The endpoints pass both facts as a `MediaViewer` (`GetMediaViewerAsync`).
- **The watchlist** puts an entry under *in Library* only when the account can open it. Otherwise the entry opens in Discover, by the title's TMDB id when the entry was saved from the library. An entry with neither is left out.
- **The calendar** prefers a copy the account can open when one TMDB id is in several libraries. It drops events in libraries the account can't see, and shows the library dot only for a title it can open. A dot from Sonarr's or Radarr's "has file" alone is cleared (`ForgetCopiesOutOfReachAsync`).
- **Continue Watching** shows only titles it can open, and still fills to its limit: the query is given the titles and shows it may open (`@restricted`, `@reachable`), and each tile is checked again afterwards, so an episode rated beyond it leaves the row though its show is allowed.
- **Playback** starts only for a title it can open (`StreamManager` with the filter, `IStreamRepository.IsOpenableAsync`) or an extra whose title it can open (`IMediaAccessGuard.CanOpenExtraAsync`). A remembered choice, up next, markers, scrub thumbnails, subtitles, artwork, played, rating, a playlist add and the Continue Watching hide answer not found for a title it can't open (`RequireOpenableMedia`, the `OpenableMediaFilter` on the route's id).
- **Lists inside a page** leave out what it can't open: up next and its playlist neighbours (a playlist it owns or a shared one), *More from this Director* and the collection and similar rows (`docs/related-titles.md`), an actor's filmography, a show's seasons and a season's episodes. `GET /api/libraries/{id}` answers not found for a library it can't see.
- **Music** follows `MusicAccessFilter` everywhere: search, artist and album pages (not found when nothing on them can be opened), top, also-played and similar artists, mixes, AI playlists, Recently Played tiles (songs and covers from openable songs only) and stations. Likes, ratings, plays, now-playing, resume points and playlist adds refuse a song out of reach. Listening Now shows only the viewer's own account (an admin sees all) and only songs it can open (`ListeningNowManager`). A song beyond the music ratings is also not found on the title routes and streams, which check whenever any limit is set, music ratings included (`LimitsAnyTitle`).

## A turned-off account

`Users.DisabledAt` (null = on). Turning off keeps everything; it only stops sign-in:

- Password sign-in (`AuthManager.LoginAsync`) checks the password first, then throws `AccountDisabledException`; `PasswordSignInService` answers 403 *Sign-in refused* with the message, so a wrong password never reveals that the account exists and is off.
- `SignInExternalAsync` (OIDC, LDAP, the one-time code) and `VerifyCredentialsAsync` (the password check when a provider sign-in links to an existing account) refuse it.
- `RefreshAsync` refuses it and revokes the token family; `GenerateProfileTokenAsync` returns not found.
- Tokens already issued die at once: `GetUserSecurityStampAsync` filters on `DisabledAt == null`, so the stamp check fails on the next request.

Folded into `ChangesSinceInitial` (`docs/database.md`); every existing account is left on.

## Discover and the release calendar

*Show Discover* and *Show the release calendar* are account switches (`Users.CanUseDiscover`, `Users.CanUseReleaseCalendar`, on by default, the editor's Discover tab), copied by templates like the rest. Off, they reach the clients through the profile token (`canUseDiscover`, `canUseReleaseCalendar`, read by `AuthExtensions`): `GET /api/server/features` answers `discover` / `releaseCalendar` false, so every client hides the entry as it does for a feature the server has off, and `RequireFeatureFilter` answers 403 on `/api/discovery` and `/api/calendar`. An admin keeps both. A change rotates the security stamp, so the account's tokens are replaced at once. Folded into `ChangesSinceInitial`; every existing account and template is on.

## Subtitle downloads

*Allow subtitle downloads* (`Users.CanSearchSubtitles`, on by default, the editor's Libraries tab) is the same kind of account switch, copied by templates. Off, the profile token's `canSearchSubtitles` is `False`, so `GET /api/server/features` answers `subtitleSearch` false and every client hides Find Subtitles, and `/api/media/{id}/subtitles/search` and `/download` answer 403 (`SubtitleSearchEndpoints`, `docs/subtitles.md`). A download is added to the title for every account, which is why an admin may want it off for some. An admin keeps it. Folded into `ChangesSinceInitial`; every existing account and template is on.

## Allowed hours

A profile can have *Allowed Access Times* (the **Schedule** tab of the profile editor, `ProfileAccessSchedule`): windows of a day, a start and an end. None means any time. The server holds every app to them.

**The times** (`WeeklyHours`) are in the time zone of whoever set them, and each block keeps its own (`ProfileAccessSchedule.TimeZone`), so 08:00 stays 08:00 when the clocks change. Someone in another time zone sees and edits them in theirs; a block without a zone is in the server's ([`schedules.md`](schedules.md)). Changing the clock or the time zone of the viewer's device doesn't open anything. An end before the start runs past midnight and belongs to the day it starts on. An end of 23:59 or 24:00 is the end of the day, and the same start and end is the whole day. Windows that touch are one. A time that can't be read is refused with a 400 when the profile is saved.

**What happens outside them:**

- Every signed-in request of the profile, a reading app's too ([`reader-apps.md`](reader-apps.md)), gets a **403** problem answer (`AccessHoursMiddleware`): title "Outside this profile's allowed hours", a `detail` such as "Kid can use Vora again tomorrow at 8:00 AM.", the same sentence as `message`, `code` `outside_allowed_hours` and `opensAt` (UTC). The sentence is in the time zone of the request (`X-Vora-Time-Zone`). It is not a 401, which an app answers by signing out.
- A video that is playing is stopped within about 15 seconds of the closing time (`AccessHoursWorker`, `ClosedProfileStreams`) with the same `stop` command an admin's *Stop* sends, and the message as its reason, in the time zone the profile last asked from. The place is kept.
- Links that need no sign-in (video pieces, direct play, music, audiobooks, books, comics, live TV, recordings) carry the profile they were made for and stop working one minute after the closing time (`ILinkViewer`, used by `StreamingTokenSigner` and the live TV passthrough tickets). An answer still being sent then, such as radio, is cut off.
- A recording that was scheduled still records.

**What stays open** (`OpenOutsideHours()` on the route): the account's profile list, PIN check and profile switch, the version and feature flags, the theme and template, the live connection (`/hubs/Vora`), the ping and end of a stream, and saving the place in an audiobook, book, comic, podcast or music queue (KOReader's too), so nothing is lost when the time runs out. `GET /api/users/profiles/me/access-hours` says whether the profile is open, when that changes, and the time zone; a client's locked screen uses it. The web client asks it every 30 seconds, and only for a profile with hours.

**Who is never held to them:** the main profile of any account, because it sets the hours of the others and no client shows a Schedule tab for it, and API keys.

**After the update.** Hours saved before the server checked them start to count at once. At its first start the server notes whether any profile has hours (`AllowedHoursNotice`, kept in `PluginSettings` under `vora_notices`, so no column was needed). If so, server admins see a notice on the web, in the client and in the admin, that names the profiles and the time zone and links to both. *Got it* ends it for every admin; *Remind me later* brings it back at the next visit. A server without such hours never shows it, also when hours are set later. `GET` / `DELETE /api/settings/allowed-hours-notice`.

`ProfileHours` keeps the hours of the profiles that have any in memory: read again every 30 seconds, and at once when a profile is saved. If they can't be read, the last known ones stay in force.

## Read-along

*Allow read-along* (`Users.CanUseReadAlong`, on by default, the editor's Libraries tab) works the same way, through the profile token's `canUseReadAlong`. Off, a book's details say nothing about read-along and `read-url?audiobookId=` answers 404 ([`read-along.md`](read-along.md)).

## Book downloads

*Allow book downloads* (`Users.CanDownloadBookFiles`, **off** by default, the editor's Libraries tab) lets reading apps download an account's e-book and comic files (`docs/reader-apps.md`). Copied by templates; an admin always may. It reaches the server's checks through the `canDownloadBookFiles` claim. Reading inside Vora's apps doesn't depend on it.

## Offline downloads

*Allow downloads for offline use* (`Users.CanSaveOffline`, **off** by default, the editor's Libraries tab) lets Vora's phone, tablet and Windows apps save titles inside the app, up to *Best video quality they can save* (`Users.BestOfflineQuality`). Copied by templates; an admin always may, in original quality. Turning it off removes what the apps saved at their next check ([`offline-downloads.md`](offline-downloads.md)).

## Recording Live TV

*Record Live TV* is set on the account and on each profile, and both count: a profile records only when its account may (or is the server admin) and it is the main profile or has the switch itself (`LiveTvPermissions.CanRecord`). A profile that may not record sees no DVR tab and no Record action on any client. See `docs/iptv-and-dvr.md` → Series recording vs single.
