# Real-time (SignalR)

## Hub

- **`Vora.Api/Hubs/VoraHub.cs`** — the SignalR `Hub`. Mapped at `/hubs/Vora`, with **long polls ended at 45 s** (`VoraHubConnections`, SignalR's default is 90 s): the Roku has no WebSocket and long-polls, and an nginx proxy (Nginx Proxy Manager) gives up on an upstream read after 60 s, so every idle poll ended in a 504 and a reconnect. Keep it under 60 s. WebSocket clients are unaffected. An unknown `/hubs/...` path is a 404, never the web app.
- **`Vora.Api/Hubs/SignalRClientNotifier.cs`** — implements `Vora.Application.Analysis.IClientNotifier`. Every push notification from the server flows through this class.

## The worker hub

- **`Vora.Api/Hubs/WorkerHub.cs`** — a second hub, for transcode workers only, never for clients. Mapped at `/hubs/workers` (same 45 s long-poll end) **only** when `Workers__Enabled` is true and `Workers__JoinToken` is set; otherwise it isn't registered and the path is a 404 like any unknown hub. See `docs/distributed-transcoding.md`.
- **Its own sign-in:** the policy `TranscodeWorker` accepts only the join token, through `WorkerJoinTokenHandler` (bearer header or `access_token` query, constant-time compare, 10 wrong tokens per address in 5 minutes then 429). The users' JWT scheme and `/hubs/Vora` are untouched: a user token can't open this hub and the join token opens nothing else.
- **Methods** (names in `WorkerProtocol`, version 2): `Register(WorkerRegistration)` answers a `WorkerRegistrationResult`; `Heartbeat(WorkerHeartbeat)` every 5 s with the worker's running jobs. Both go to `IWorkerRegistry`; a disconnect removes the worker, and `TranscodeWorkerWatchdog` aborts a connection 15 s after its last heartbeat. Either way `IWorkerJobs.WorkerLeft` hands back the worker's jobs. It sends nothing through `IClientNotifier` and has no groups.
- **Jobs** (only with `Workers__Dispatch`; `docs/distributed-transcoding.md`): the server sends `StartJob` and `StopJob` to one connection through `IWorkerChannel` (`SignalRWorkerChannel` over `IHubContext<WorkerHub>`), and asks `PauseJob` / `ResumeJob` as **client results** (`InvokeAsync<bool>`, 5 s timeout; the worker answers whether ffmpeg took the key). The worker invokes `JobStarted` and `JobExited` and sends `JobProgress`; `WorkerJobs` takes each only from the connection the job was sent to. A worker's handlers return at once and do the work in the background, so a `StopJob` is never stuck behind a starting job.

## Adding a new real-time event

1. Add a method to `IClientNotifier` in `Vora.Application/Analysis/`. Use an `Async` suffix and document the arguments via parameter names (no XML doc).
2. Implement it in `SignalRClientNotifier`.
3. Call the manager method that wraps the notifier (don't call the hub directly from endpoints).
4. On the frontend, subscribe via the `useSignalREvent` hook (see `src/hooks/useSignalREvent.ts`):

```ts
useSignalREvent("LibraryUpdated", useCallback(() => {
    fetchData(true);
}, [fetchData]));
```

The hook handles connect/disconnect and re-subscribes on remount automatically.

## Naming

Events use PascalCase verbs in past tense matching backend method names: `LibraryUpdated`, `MediaItemUpdated`, `DvrSessionsUpdated`, etc.

## Audience scoping

Most notifications go to `Clients.All`. Two patterns to be aware of:

- **`LibrariesChanged`** goes to `Clients.All` with **no payload** when a library is created, renamed or deleted, or a backup with libraries is restored. Clients read `GET /api/libraries` again, which answers only what the profile may see, and redraw their menu; a failed read keeps the menu as it is. An access change is not this event: the libraries are in the token, so `UserAccessUpdated` / `ProfileAccessUpdated` apply. What is inside a library is `LibraryUpdated`.
- **`VideoPeopleChanged`** goes to `Clients.All` with **no payload** after any change to the people of Other Videos or their tags. Clients ask `/api/people` again, which answers only what the profile may see.
- **Admin-scoped events** target `Clients.Group("admins")` — connected admins are added to that group in `VoraHub.OnConnectedAsync` based on the `IsAdmin` claim. Used by `AdminAlert`, `AdminAlertUnreadChanged`, `RequestQueueChanged` (a request was created, approved or deleted, so the number of requests waiting for a decision changed: `RequestManager` sends it, and the admin sidebar re-reads its Request Queue count; see `docs/frontend-admin.md`), `LogEntryBatch`, `BackupCreated`, and `BackupRestored` so only admins receive these.
- **`AdminThemeChanged`** goes to `Clients.All` (not the `admins` group) because `ThemeProvider` mounts at the app root and any authenticated session — admin or not — needs to re-apply CSS variables when the server theme changes. The payload is the new theme id (string).
- **Account-scoped events** target `Clients.Group(VoraHub.UserGroupName(accountId))` — every session of the account joins that group on connect. Used by `UserAccessUpdated` (an admin changed the account's library, Live TV or request access; the payload is the account id).
- **Profile-scoped events** target `Clients.Group(VoraHub.ProfileGroupName(profileId))` — sessions join their profile group on connect. Used by `ProfileAccessUpdated` (an admin or the account owner edited or deleted the profile; the payload is the profile id), `ClientSettingsChanged` (an admin changed the profile's client settings or one of its devices' settings; the payload is the profile id, and the web re-reads the device's playback settings; a change to the server's device defaults sends the same event to every client with no payload; the TV apps do not listen, see `docs/client-settings.md`), `MusicMixesUpdated`, `MusicHistoryUpdated` (a play was stored for the profile; the clients reload the music For You Recently Played row, see `docs/music-and-audio.md`), `MusicResumeUpdated` (a music resume point was saved or cleared for the profile, or a podcast episode save changed its Continue Listening row; the clients reload the Continue Listening row and the Continue Listening Home row, payload the profile id, see `docs/music-and-audio.md`), `RadioPrefsUpdated`, `ChannelFavoritesUpdated` (the profile's Live TV or radio favorites changed — the guide and the Home favorites rows refetch; see `docs/iptv-and-dvr.md`), `FavoritesChanged` (the profile marked or unmarked a favorite book, comic, series or person; payload the profile id, clients read `GET /api/favorites` again, see `docs/favorites.md`), `ProgramRemindersUpdated` (a programme reminder was set or cancelled from any device; the payload is the profile id, and the guide refetches `GET /api/iptv/reminders`), `ProgramReminderDue` (a programme the profile asked to be reminded of starts within two minutes; the payload is the `ProgramReminderVM` with its channel ready to play, sent once by `ProgramReminderWorker`; see `docs/iptv-and-dvr.md`), `WatchlistUpdated` (a title was added to or removed from the profile's watchlist, from any device — `WatchlistManager.ToggleAsync` sends it once the change is saved; see `docs/frontend-client-ui.md`), the profile-targeted `ClientTemplateConfigurationChanged`, and `UserMediaStateUpdated`. The last fires when a profile's own watch state changes — `StreamManager.StopSessionAsync` (resume position finalized) and `UserMediaStateManager.SetMediaPlayedStateAsync` (manual played toggle) — so the Home "Continue Watching" rail live-refreshes on the device that watched and any other device on the same profile. Payload is the profile id (string); Home subscribers ignore the arg and just refetch. Not fired per-ping (heartbeats write resume position but would be far too chatty to notify on). `DownloadReady` (`{ kind, id }`: something a device asked to save is ready, `docs/offline-downloads.md`) goes the same way.

A profile-scoped or account-scoped event reaches that profile's or account's sessions and no one else, admins included. A client can rely on that: `UserAccessUpdated` and `ProfileAccessUpdated` each raise a blocking "re-select your profile" prompt in the Android, Roku, tvOS and iOS apps without comparing the payload id (the web does compare it), so an admin session must never be in their audience. Send to the admin group only for an event that is about the server, not about a person.

## Coalesced admin streams

Some admin-only events would be too chatty if sent per-occurrence:

- **`LogEntryBatch`** — server log entries. `LogBroadcastHostedService` (`Vora.Application/Logging/`) windows entries into ~150 ms / 200-entry batches and pushes the batch as one payload. The admin Logs page consumes this via `useSignalREvent<LogEntryVM[]>('LogEntryBatch', ...)`. See `docs/logs.md`.
- **`BackupCreated` / `BackupRestored`** — fired once per operation by `BackupManager`. Payloads: a file name (string) and `{ fileName, sectionKeys: string[] }` respectively. The admin Backups page subscribes to refresh the list and invalidate caches. See `docs/backups.md`.

## Frontend client

`@microsoft/signalr` connects against `/hubs/Vora` on the active server. The connection is managed centrally so individual `useSignalREvent` calls share one socket. Don't open a second connection from a component.
