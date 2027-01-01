# Server logs

Vora captures every `Microsoft.Extensions.Logging` entry into an in-memory ring buffer + a daily-rolling file, exposes filtering/search/runtime-level controls through an admin page, and live-streams new entries to connected admins via SignalR.

## Capture pipeline

All in `Vora.Application/Logging/`:

- **`InMemoryLogBuffer`** — thread-safe ring buffer (default 10,000 entries, configurable via `Logging:Vora:BufferCapacity`). Drops oldest on overflow. Raises an `EntryAppended` event consumed by the SignalR broadcaster.
- **`LogFileSink`** — `IHostedService` writing to `StoragePaths:Logs/vora-yyyyMMdd.log` (`vora-yyyyMMdd.N.log` past the size cap). Backed by a bounded `Channel<LogEntry>` (drop-oldest) so logging never blocks the request path. Prunes files older than `Logging:Vora:RetentionDays` (default 14) by the date in the name. The date is written and read with the invariant culture: under a Thai culture the old code wrote a Buddhist year and read Gregorian names as five centuries old, pruning every log.
- **`LogLevelOverrideProvider`** — runtime per-category overrides with longest-prefix match. The default level is read from `Logging:LogLevel:Default` at startup and can be changed at runtime from the admin Logs page.
- **`VoraLoggerProvider`** — `ILoggerProvider` that fans every entry into the buffer + file sink, gated by the override provider. Registered in `AddVoraLogging` (`Vora.Api/Extensions/ServiceRegistrationExtensions.cs`) before `builder.Build()` so it captures startup logs.

The framework filter for `VoraLoggerProvider` is forced to `Trace` so the override layer does the real gating — otherwise the global `Logging:LogLevel` would block Debug/Trace before our provider sees them.

## What a line is about

A line about a book or comic carries a `LogSubject` (`Vora.Application/Logging/LogSubject.cs`): library, library id, item, item id and job. Open one around the work, and every line written inside carries it, also lines from the classes it calls:

```csharp
using var subject = _logger.BeginScope(new LogSubject { Item = book.Title, ItemId = book.Id, Job = ReadingJobs.Reading });
```

Inner scopes add to outer ones; an inner scope that names another item or library replaces that pair whole, so a name never stands beside another item's id. `VoraLoggerProvider` keeps only scopes of this type, so the web server's own scopes stay out. The file and the `.txt` export write it after the message as `{library: …, item: …, item id: …, job: …}`. It is set by the scans of books and comics, genres and details, read-along, opening and narrating an e-book, comic pages, panels and text, audiobook segments and KOReader sync. A new job on books or comics opens one too. Never put text of a book, a note, a highlight or a comic's balloons in a line; file paths are fine.

## Problems the readers report

`POST /api/reading/errors` (any signed-in profile) writes one **warning** under `Vora.Clients.Reading` with the app, its version, the device, the title and the place: `ReaderErrorManager` (`Vora.Application/Books/Activity/`). The body is `kind` (`chapter`, `page`, `narration`, `audio`, `reader`, `open`), `message`, `itemId`, `position` and `version`; device and app come from the usual device headers. A locator sent as `position` is cut down to its file and percentage, because it quotes the book. A title the profile may not open is not named. At most 6 a minute from a device and 30 from a profile are written (`ReaderErrorLimiter`), the rest get a 429 the app ignores. The answer is 204 with no body. An app sends it when a reader shows the person an error, never for one it got over by itself, and never waits for the answer.

## Query + control

`Vora.Application/Logging/LogManager.cs` exposes:

- `Query(LogQueryRequest)` — filter by level set, category prefix (case-insensitive), free-text (over message, exception and what the line is about), item id, library id, since/until, `beforeId` paging.
- `Export(request, "txt" | "json")` — full filtered set as a download stream, named `vora-logs-<UTC yyyyMMdd-HHmmss>.txt|json` (invariant culture).
- `GetLevelState()` / `SetLevel(category, level)` / `ClearOverride(category)` — manage runtime overrides.
- `GetKnownCategories()` — the distinct categories currently in the buffer (for the UI's autocomplete).

Endpoints (`Vora.Api/Endpoints/LogEndpoints.cs`) live under `/api/admin/logs` and are gated by the `AdminOnly` policy.

## Live tail

`LogBroadcastHostedService` subscribes to `InMemoryLogBuffer.EntryAppended` and coalesces entries into ~150 ms windows (or 200-entry batches), broadcasting them as `LogEntryBatch` to the `admins` SignalR group via `IClientNotifier.NotifyLogEntriesAsync`. See `docs/realtime.md` for the broader hub conventions.

## Admin Logs page

`Vora.Web/src/pages/Admin/LogsPage.tsx`. Sticky `PageHeader` with action buttons (Pause/Follow, Export `.txt` / `.json`, Log Levels drawer). Sticky filter bar: level chips (multi-select), category input, search input, time range presets (5m / 1h / 24h / Custom). A row about a book or comic shows its title; expanded, it offers chips that narrow the page to that item or library. **View log** on a book's, issue's or series' admin menu, on a failed read-along and on a file that couldn't be read opens the page that way (`components/Admin/logLinks.ts`, `?itemId=&item=` or `?search=`) over all time. Each row is a single line; rows with exceptions are expandable and reveal the formatted stack trace.

Follow mode auto-scrolls when new entries arrive. If the admin scrolls up or hits Pause, a floating "N new entries below ↓" pill appears.

The **Log Levels** drawer (slide-over at `z-[200]`) shows the default level, the list of active overrides (each with a per-row dropdown + Reset), and an "Add override" form with category autocomplete sourced from `GetKnownCategories()`.

## Storage paths

`StoragePaths:Logs` (env: `StoragePaths__Logs`) selects the file-sink directory. The default `docker-compose.yml` mounts `/app/data/logs` under the existing `./Vora-data:/app/data` volume so files survive container rebuilds.

## Things to be careful about

- **Secrets in log messages.** The viewer page renders raw messages verbatim. Don't log API keys or passwords — and the plugin-settings env seeder explicitly redacts values so they never reach this pipeline (see `docs/plugins.md`). IPTV provider addresses carry logins (Xtream puts the password in the path), so every IPTV log line, `LastError` and ffmpeg output that can hold one goes through `IptvUrlRedactor`, and the IPTV `HttpClient` logs through `IptvHttpClientLogger` instead of the framework's logger, which writes the full path (`docs/iptv-and-dvr.md`, Providers that need an account).
- **Bumping levels to Trace can be expensive.** The override provider gates each entry, but very chatty categories at Trace will still hit the ring buffer + file sink. Use overrides for short-lived debugging, not as a default.
- **Ring buffer is process-local.** Restart the container and the buffer empties. The file sink is the persistent record.
