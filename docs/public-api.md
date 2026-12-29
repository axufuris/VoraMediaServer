# Public API and outgoing webhooks (issue #576)

Vora has a small, stable API for scripts, dashboards and home automation, under `/api/v1`, and outgoing webhooks that tell another service when something happens. Both are set up by the admin in **Admin → External Connections**, on the **API Keys** and **Outgoing Webhooks** tabs. The rest of `/api` is the apps' own API: it changes with the apps and an API key is never accepted there.

## API keys

- **Made by the admin** on the API Keys tab: a name, what the key may do (scopes), the profile it acts as, optionally the addresses it may be used from and an expiry date. The key (`vora_` and 64 hex characters) is shown **once**, when it is made; the server keeps only its SHA-256 hash and its first 12 characters (`Prefix`, shown in the list). A lost or leaked key is **replaced** (`POST /api/integrations/api-keys/{id}/replace`, **Replace key** on the tab): a new secret with the same name, scopes, profile, networks and expiry, shown once, and the old one is refused from that moment. The body is optional: `{ "expiresAt": "…" }` gives the new key a new expiry in the same step (it must be in the future, else 400), and without it the key keeps the expiry it has. **An expired key is replaced only with a new expiry** (400 "This key has expired: give the new key an expiry date in the future." without one): the new secret and the expiry are written in one update, so the old secret, perhaps the one that leaked, never works again in between. The tab's **Replace key** on an expired key opens a dialog that asks for the new expiry; editing an expired key's expiry instead brings back its old secret, which is the admin's choice.
- **The profile is chosen every time**: the form starts with none picked and will not save without one. Picking a profile on the admin's account shows a warning, because such a key sees every library and its requests go through the admin's approval settings; a profile made for the key, with only the libraries it needs, is safer. A profile with access hours shows a note too: the server doesn't check access hours (only the apps do), so a key acting as that profile works at any hour.
- **A key can be paused** (the **On** switch, `IsEnabled`): a paused key is refused with 401 and a message saying it is paused, until it is turned back on. Nothing else about it changes.
- **Sent in the `X-Api-Key` header.** A key in the address or in `Authorization` is not read.
- **A key acts as one profile**, and that profile's limits apply to everything it reads: its libraries, its ratings, its account's switches. A key acting as a child's profile sees only what the child sees. **A key is never an admin**, even one acting as the admin's own profile: its claims carry `isAdmin` false, and no `/api/v1` route can change accounts, settings or another key. There is no way to make another account an admin, through a key or otherwise.
- **A key stops working** when it expires, is paused, deleted or replaced, when its profile is deleted (the key goes with it, `ON DELETE CASCADE`), or when its account is turned off. **Changing the account's password does not stop its keys**: pause, replace or delete them for that. A refused key answers 401 with a JSON `error` saying why (unknown, paused, expired, not from an allowed address, account turned off). The key is looked up first: an address that sent 20 unknown keys in 5 minutes is answered 429 for further unknown keys until the 5 minutes pass (`ApiKeyAttempts`), while a real key from that address is still accepted, so guessing can't lock a dashboard out. Every key shares the `public-api` rate limit: 600 requests a minute per key.
- **Allowed networks** are single addresses or CIDR networks (`192.168.1.0/24`, `2001:db8::/32`), at most 32, stored masked; IPv4-mapped IPv6 addresses are read as IPv4. None listed means any address. **The address checked is the connection's own** (the reverse proxy's, behind one) unless the admin has named the proxy in `ForwardedHeaders:KnownProxies` or `ForwardedHeaders:KnownNetworks` (`ForwardedHeaders__KnownProxies__0=172.18.0.2` in Docker); only then is the address the proxy forwards believed. The server's default of trusting any private-network peer to forward is not used for keys, because anything on the LAN could then claim an allowed address. The same address counts the unknown keys for the 429, and is the one the `auth.sign_in_failed` webhook reports and throttles by (`ClientAddressExtensions.GetTrustedClientAddress`, the direct address kept by `RememberDirectAddress` before `UseForwardedHeaders` rewrites it). The form says so under the networks field.
- **Last used** time and address are recorded at most once a minute per key, sooner when the address changes.
- **Not backed up**: a restored server would hold keys nobody can see; make them again after a restore (`BackupCoverageTests` lists `ApiKeys` as a secret).

### Scopes

| Scope | Lets the key | Every account? |
| --- | --- | --- |
| `activity:read` | See what is playing, the watch history, every profile's name, and how many streams `GET /server` counts | Yes |
| `activity:control` | Stop a stream, with a message for the viewer | Yes |
| `library:read` | List libraries and look up, search and list titles; the key's own profile's watched state and Continue Watching | No, the profile's libraries |
| `library:scan` | Start a library scan | Yes |
| `requests:read` | List requests and their status | Yes |
| `requests:write` | Request a title as the key's profile | No, the profile's own rules |
| `watched:write` | Mark titles watched or unwatched for the key's own profile | No, the profile's own titles |

Activity and requests are server-wide: a key with `activity:read` sees every account's streams, whatever its profile. A route the key has no scope for answers 403 and names the tab where the scope is given.

## Routes

All under `/api/v1`, JSON, enums as strings. The OpenAPI description of exactly these routes is `GET /api/v1/openapi.json`. It is served to an admin who is signed in (the API Keys tab downloads it) or to any key; it is not public.

| Route | Scope | What it answers |
| --- | --- | --- |
| `GET /server` | any key | Name, version, server id, the key's name and scopes; `updateAvailable`, a newer release's version, else null: on a Windows install from the update check, which runs 2 minutes after the server starts and every 8 hours; on Docker from GitHub's latest release, asked on the same schedule but **only while a saved, turned-on webhook wants `server.update_available`**, so on Docker it stays null without one (and until the first check after one is added); `activeStreams` (the videos playing, as `/activity` counts them) only for a key with `activity:read`, null for any other |
| `GET /activity` | `activity:read` | Videos playing now: who, what, where, how. Music is not listed (a song's play is only in the webhooks, under a `sessionId` of its own) and trailers are left out |
| `POST /activity/{sessionId}/stop` | `activity:control` | Stops a video stream from `/activity`: ends it on the server at once (announced as `playback.stopped` once) and tells its player to stop, 202; 404 when the stream had already ended, though its player is still told to stop and a stream the sweep ended is kept from coming back; 404 for an id that is no stream, a music `sessionId` and an ended trailer. Body `{ "message": "…" }` optional |
| `GET /history?offset=&limit=&profileId=&since=` | `activity:read` | Watch history, newest first, a page; `since` (an ISO time) keeps plays last seen at or after it |
| `GET /profiles` | `activity:read` | Every profile with its account's name (`id`, `name`, `accountName`), to name the profiles in activity and history |
| `GET /libraries` | `library:read` | Libraries the profile can open, with counts per kind |
| `GET /libraries/{id}/items?type=&offset=&limit=` | `library:read` | A page of the library's movies and shows (songs in a music library), by sort title, or one `type`; 404 for a library the profile can't open |
| `POST /libraries/{id}/scan` | `library:scan` | 202, or 404 |
| `GET /items/recently-added?libraryId=&type=&offset=&limit=` | `library:read` | A page of the newest movies, shows and episodes, or one `type` |
| `GET /items/lookup?tmdbId=` (or `tvdbId`, `imdbId`) | `library:read` | Titles with that id; exactly one id per call |
| `GET /items/search?q=&offset=&limit=` | `library:read` | A page of titles whose name holds every word, at least 2 characters |
| `GET /items/{id}` | `library:read` | One title, 404 when the profile can't open it |
| `GET /items/{id}/children` | `library:read` | A show's seasons or a season's episodes, in order, only those the profile can open; empty for other titles; 404 as above |
| `GET /items/{id}/state` | `library:read` | The key's own profile's state: `isWatched`, `positionSeconds`, `durationSeconds`, `lastPlayedAt`; for a show or season `watchedEpisodes` of `totalEpisodes` too |
| `POST /items/{id}/watched` / `DELETE /items/{id}/watched` | `watched:write` | Mark a movie, show, season or episode watched or unwatched for the key's own profile, as the apps do (`IUserMediaStateManager.SetMediaPlayedStateAsync`): 204, 400 for a song, 404 as above |
| `GET /continue-watching?limit=` | `library:read` | The key's own profile's Continue Watching row, as Home has it: 20 titles unless `limit` says otherwise, at most 50 |
| `GET /requests?status=&offset=&limit=` | `requests:read` | A page of requests, newest first |
| `GET /requests/{id}` | `requests:read` | One request |
| `POST /requests` | `requests:write` | Request `{ "tmdbId": "438631", "type": "movie" }` (or `show`); `tmdbId` may be a number too |

**Types**: `type` is read without regard to case and by any of its names, the same on every route: `movie`, `show` (`tvshow`, `tv`, `series`), `season`, `episode`, `track` (`song`), and the plural of each (`movies`, `shows`, `tvshows`, `seasons`, `episodes`, `tracks`, `songs`), so `?type=show` and `?type=TvShow` are the same and `POST /requests` takes `Movie` or `TvShow` as well (`ApiMediaTypes`, one table that the 400's list of names is made from). As a query value it may also be the number of its kind as the first release read it (`0` movie, `1` show, `2` season, `3` episode, `4` track), so older scripts keep working; `POST /requests` takes names only, and only `tmdbId` may be a JSON number. The OpenAPI document lists `Movie`, `TvShow`, `Season`, `Episode` and `Track` as the query's values, with the other names in its description (`MediaTypeQueryFilter`). Answers always name it as `ApiMediaType` does. An unknown `type` is a 400 with an `error`; `POST /requests` answers any type but a movie or a show as `Invalid`.

**Errors**: every refusal under `/api/v1` carries an `error` with what went wrong. A body or a query value that can't be read at all (not JSON, a list where a value goes) is a 400 problem answer whose `error` says to send the documented shape (`PublicApiProblems`).

**Pages**: the routes that say so take `offset` (default 0) and `limit` (default 25, at most 100) and answer `{ "items": [...], "offset": 0, "limit": 25, "total": 312 }`, `total` counting every match, so a client pages until `offset + limit >= total`.

Every title (`ApiMediaVM`) carries its Vora id and its own `ids` (`tmdbId`, `tvdbId`, `imdbId`); an episode or season also carries its show's (`showId`, `showIds`). Now-playing and history entries carry the same ids, so a tracker can match what was watched without asking again.

**A request through a key** is made as the key's profile, so that account's request rights and approval rules decide whether it is sent or waits (`docs/request-approval.md`). The title is also added to the profile's watchlist, as it is in the apps. The answer's `outcome` (`ApiRequestOutcome`):

| `outcome` | Status | When |
| --- | --- | --- |
| `Requested` | 201 | A new request was made, with the request; the message says whether it was sent or waits for approval |
| `AlreadyRequested` | 200 | Someone asked for it before and the request is still open or done; the key's profile is added to it |
| `Declined` | 409 | It was asked for before and the admin declined it |
| `InLibrary` | 409 | The profile can open it on this server; `mediaId` is the title |
| `NotAllowed` | 403 | The account may not request, requests are off, or the request wasn't made |
| `NoServer` | 422 | No request server takes that type |
| `NotFound` | 404 | TMDB has no such title |
| `Invalid` | 400 | No TMDB id, or a type other than movie or show |

The library check reads only titles the key's profile can open. A title on the server that the profile can't open is answered as the web app answers it: it goes on the profile's watchlist, no request is made and the answer is `NotAllowed` ("The request wasn't made.") with no title id. That answer can still tell a key that such a title is on the server, in a library the profile can't open, since a title that isn't there would have been requested; it can't be hidden without a false answer. The API Keys tab warns about this when **Make requests** is ticked for a profile with library or rating limits.



## Outgoing webhooks

Made on the Outgoing Webhooks tab: a name, an `http`/`https` address (no user name or password in it, at most 2048 characters), a format and the events to send. Saved webhooks are backed up (`settings.outgoing-webhooks`); their signing secrets are sealed with the server's DataProtection keys, so a webhook restored on another server needs **New secret** before it is signed again. A restore reloads the dispatcher's list at once (`IOutgoingWebhookPublisher.WebhooksChanged`, called by `BackupManager` after the restore commits).

**Addresses are the admin's to choose and may be on the LAN** (`http://homeassistant.local:8123/…`): the server posts to whatever address is saved, so only the admin can add one. Redirects are never followed (`AllowAutoRedirect = false`), so an address can't send the server's post somewhere else.

| Event | When |
| --- | --- |
| `playback.started` / `paused` / `resumed` / `stopped` | A video stream or a song starts, pauses, carries on or ends. Music counts as `kind: "music"`, with a `sessionId` made for each play of a song, the same on its start and its stop. A video stream whose player stops pinging without saying so ends 5 minutes after its last ping (`DeadSessionThreshold`), found by `StoppedStreamWebhookWorker`, which looks every minute while a webhook wants `playback.stopped` (and by `/activity`, `GET /server` with `activity:read`, the Dashboard, and the remote-bandwidth check when a stream starts from outside the home with an upload limit set, `BandwidthLimitAsync`), so `stopped` comes 5 to 6 minutes after the last ping. **Such a stream comes back** if its player pings again (a phone that was locked while paused): the stream is the same `sessionId`, it is announced as `started` again (then `paused` if the ping says so), and the ping records its position, watched state and Continue Watching as any ping does. The silence is counted as paused time, whatever the ping says, so the history's watched minutes leave it out. Only the account that started a stream can ping it (`PUT /api/streaming/sessions/{id}/ping` answers 404 for another account's stream, as for one that doesn't exist; `DELETE` on another account's stream does nothing). A stream the player stopped, that another play on the same device replaced, or that the admin stopped (the Dashboard or `POST /activity/{id}/stop`: playing or gone silent, the stop ends it on the server, so it never comes back; for one that had already ended they answer 404), stays ended; the sweep stamps `EndedAt` at the last ping and every other end stamps a later time, which is how the two are told apart (`ReviveSweptSessionAsync`). `paused` is held 2.5 seconds (`PlaybackPauseHold`) and dropped if the stream stops or is replaced within them, so the pause a player sends as it closes or moves to the next episode is not announced; a pause shorter than that is dropped with the `resumed` that ended it. The hold is taken whenever a webhook wants `paused` or `resumed`, so a webhook that wants only `resumed` hears no resume for a pause that was dropped. It is reserved the moment the pause is seen, before the stream's details are read, so a resume or a stop that comes while they are read still drops it. Trailers send none of these |
| `media.watched` | Playing a movie or an episode takes it past 90%, so it becomes watched for that profile (once each time it turns watched, not on every ping after). Marking a title watched by hand, in the apps or with `POST /items/{id}/watched`, sends nothing |
| `library.item_added` | A scan or a watched folder adds a title: a new show once (not its seasons and episodes), a new season of a known show as the season, new episodes of a known season one by one, a new album once. A library's first scan announces nothing, a title is announced once, at most 100 per scan: past 100 the rest are not announced and not remembered, and the log says how many were left out |
| `library.scan_finished` | A full library scan finished, with how long it took |
| `request.created` / `approved` / `available` | A request is made, sent to Radarr or Sonarr, or its title arrives |
| `recording.finished` | A DVR recording finished converting and can be watched |
| `server.update_available` | A newer Vora release is out: on a Windows install from the update check, on Docker from GitHub's latest release, checked every 8 hours and only while a loaded webhook wants this event (GitHub is never asked otherwise); once per version while the server runs |
| `auth.sign_in_failed` | A password sign-in was refused; once a minute per address and login |
| `test` | **Send test** on the tab |

**JSON format** (the default) posts the envelope: `event`, `id` (one per event, the same on every retry), `occurredAt`, `server` (`id`, `name`, `version`), `media` (the title, as the API answers it, when the event is about one) and `data` (the event's own fields). Headers: `X-Vora-Event`, `X-Vora-Delivery` (the envelope's id), `X-Vora-Timestamp` (Unix seconds) and `X-Vora-Signature: sha256=<hex>`, the HMAC-SHA256 of `<timestamp>.<body>` with the webhook's secret. To check one:

```python
import hashlib, hmac, time
def is_from_vora(secret: str, headers, body: bytes) -> bool:
    stamp = headers["X-Vora-Timestamp"]
    if abs(time.time() - int(stamp)) > 300:
        return False
    expected = "sha256=" + hmac.new(secret.encode(), stamp.encode() + b"." + body, hashlib.sha256).hexdigest()
    return hmac.compare_digest(expected, headers["X-Vora-Signature"])
```

**Discord format** posts a Discord message with one embed (title, a sentence, the time, the server's name as footer, `allowed_mentions` empty so a profile named `@everyone` pings no one). Every name in the sentence (profiles, titles, shows, artists, libraries, devices, channels, logins, addresses, versions, requesters) goes through `DiscordText.Escape`, which puts a backslash before each of `` \ * _ ~ ` | < > [ ] ( ) # ``, before a leading `-` and before the `.` of a leading number when a space or the end follows it (`1. `, never a version such as `1.8.0` or an address), turns line breaks into spaces, and puts a zero-width space (U+200B) between the `:` and `//` of any `scheme://` and between `www` and its `.`. So markdown, masked links (`[click](https://…)`), bare addresses Discord would make clickable (a login of `https://evil.example/x`), `<https://…>`, and mentions, channels, emoji and timestamps written as `<@…>`, `<#…>`, `<:…:…>` or `<t:…>` all show as text; the zero-width space is invisible but copied with the text. `@everyone` and `@here` show as text and ping no one through `allowed_mentions`. The embed's title is the event's name and its footer the server's name, both set by the server or the admin. It is not signed; Discord's webhook address is its own secret, and the tab shows no signing secret for a Discord webhook, neither when it is added nor when it is edited.

**Delivery**: each webhook gets its events in order, one at a time. An attempt waits 10 seconds; a timeout, a refused connection, 429 or a 5xx is tried again after 2 and 15 seconds. Redirects are not followed. The last 200 deliveries (event, outcome, status, attempts, time, the start of the answer) are kept in memory and listed under the webhooks; a failure after every try is also logged as a warning. A delivery that throws is logged and the next one still goes.

Each delivery is sent with the webhook as it is **when it is sent**: its current address, format and secret, and only if it still wants the event. A webhook deleted or turned off has its waiting deliveries dropped (logged with their count). The dispatcher loads the list of webhooks when the server starts, keeps it 30 seconds, and reads it again at once after any change on the tab or a restore. Events queue in memory (2000 for all, 500 waiting per webhook; the oldest is dropped first, and a dropped delivery is logged as a warning) and are lost on a restart.

## Where the code is

- `Vora.Application/Integrations/`: `ApiKeyManager` (keys, validation, pausing, replacing, `AuthenticateAsync`), `ApiScopes`, `ApiKeyFormat`, `ApiKeyNetworks`, `PublicApiManager` and `PublicApiModels` (the `/api/v1` answers, `ApiPage` / `ApiPaging`, `ApiRequestOutcome`), `OutgoingWebhookManager`, `OutgoingWebhookEvents`, `OutgoingWebhookPayloads` (envelope, signature, Discord, `DiscordText`), `OutgoingWebhookDispatcher` (the queue, retries and `OutgoingWebhookLog`), `AddedTitleAnnouncer`, `PlaybackWebhooks`, `SignInFailureWebhooks`.
- `Vora.Application/Streaming/StreamCommandManager`: stopping a stream, for the admin's Dashboard and `POST /activity/{id}/stop` alike: a video stream is ended on the server (`StopVideoSessionAsync`, announced as `playback.stopped` only by the call that ended it) and its player is sent the stop over SignalR even when it had already ended; the answer is true (200 / 202) only when this stop ended it. Players match the stop to their own `sessionId`, so a stop for an old stream never touches a newer one. Play and pause go only to a stream still playing.
- `Vora.Infrastructure/Persistence/Repositories/PublicMediaQueries`: the `/api/v1` title queries, every one through `MediaAccessRules.Visible`.
- `Vora.Application/Auth/ProfileAccessClaims`: the profile's claims, shared by the profile token and the key, so a key can never see more than its profile.
- `Vora.Api/Authentication/ApiKeyAuthenticationHandler` (scheme `ApiKey`), `Vora.Api/Extensions/ClientAddressExtensions` (the address a key is checked against), `Vora.Api/Endpoints/PublicApiEndpoints` (routes and policies: `PublicApi`, `PublicApi:<scope>`), `PublicApiDescription` (the `public-v1` OpenAPI document), `IntegrationEndpoints` (the admin's `/api/integrations/api-keys` and `/api/integrations/webhooks`). A body that may be left out (`POST /activity/{id}/stop`, a key's `/replace`) is read by `OptionalJsonBody<T>`, not `[FromBody] T?`: routing turns a request with no `Content-Type` away from a `[FromBody]` route, whatever its nullability, and the `/api` fallback answered it 404. No body or an empty one reads as none, a body has to be JSON (400 otherwise), and `OptionalJsonBodyFilter` puts it in the OpenAPI document as an optional JSON body.
- Keys authenticate only on `/api/v1` routes: those routes ask for the `ApiKey` scheme by policy, and the default scheme stays the JWT bearer, so a key sent to any other route is simply not read.
- `Vora.Infrastructure/Workers/StoppedStreamWebhookWorker` ends silent streams every minute while a webhook wants `playback.stopped`; `EndDeadSessionsAsync` answers only the streams that one call ended (`UPDATE … RETURNING`), so each stop is announced once. `ServerUpdateCheckWorker` asks GitHub on Docker only while a webhook wants `server.update_available`. `StreamManager.PingSessionAsync` writes a ping only to a stream that is still playing (`RecordPingAsync`, a conditional update that answers whether the stream was paused before it, so a pause or resume is announced against what the row held, and a ping can't undo a stop), and brings back one the sweep ended with a single conditional update that clears `EndedAt` and writes the ping under the same "swept, no later play on the device" condition (`ReviveSweptSessionAsync`); a ping that loses that update to another ping is recorded as an ordinary one, so the stream is announced as started once; a stop (`StopVideoSessionAsync`) and a new play on the device (`EndActiveSessionsForDeviceAsync`) end streams with `UPDATE … RETURNING` too, so each stop is announced once, by whichever ended it.
