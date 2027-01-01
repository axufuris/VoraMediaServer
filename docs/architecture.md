# Architecture

Vora follows a layered/clean-architecture-style design. Domain at the core, Application around it, Infrastructure and Api on the outside, with a separate React frontend and a runtime plugin system.

## Solution layout

All source lives under `/src`. The solution is `Vora.slnx` at the repo root.

### Backend projects

- **`/src/Vora.Api`** — Entry point. Minimal API endpoints. Stays thin: parse requests, call into Managers/Services, return responses. See `docs/backend-conventions.md` for the endpoint pattern.

- **`/src/Vora.Application`** — Business logic layer:
  - **Managers** and **Services** (the actual logic)
  - **Repository interfaces** (defined here so other projects depend on abstractions)
  - **View Models** consumed by the frontend (`*VM`)
  - **DTOs** crossing layers (`*Dto`)
  - **Requests** (inbound API bodies, `*Request`) and **Responses** (`*Response`)

- **`/src/Vora.Domain`** — Pure domain library:
  - Database **entities**
  - **Enums**
  - No dependencies on other projects in the solution.

- **`/src/Vora.Infrastructure`** — Database and external-system code:
  - **Repository implementations** (fulfill interfaces from `Vora.Application`)
  - **EF Core DbContext** (split into partials and Configure* helpers)
  - **FFmpeg analyzer**, filesystem analyzers
  - **Workers** (background hosted services)
  - **Migrations** in `/Migrations`
  - The server's side of transcoding: sessions, seeks, encode slots, the CPU retry, the throttle loop, and when to launch, pause and stop FFmpeg (through `ITranscodeExecutor`)

- **`/src/Vora.Transcoding`** — The transcoding core, apart so a transcode worker can share it. References only `Vora.Domain` (for the shared enums and `ServerSetting`) and `Microsoft.Extensions.Logging.Abstractions`:
  - **Playback FFmpeg arguments** (`PlaybackArguments.Build`, from the decision, `TranscodeOptions` and the hardware)
  - **The FFmpeg run** (`ITranscodeExecutor`, `LocalTranscodeExecutor`: build the arguments for a `TranscodeJob`, start FFmpeg, progress from stderr, the pause and resume keys, stop, one exit report)
  - **GPU discovery and the hardware tests** (`HardwareResolver`, `GpuDeviceDiscovery`, `HardwareProbe`, `HardwareArguments`)
  - **Segments**: the plan, the keyframe readers, publishing finished segments (`SegmentFiles`), throttling decisions
  - **Readers and helpers**: `TranscodeSummary`, `TranscodeProgress`, `SegmentProbe`, `SourceDuration`, `HostEnvironmentDetector`, `ProcessExtensions`
  - **The worker protocol** (`Workers/`, namespace `Vora.Transcoding.Workers`): `WorkerProtocol` (version, hub path, method names, the 5 s heartbeat and 15 s timeout) and the plain records both sides send (`WorkerRegistration`, `WorkerRegistrationResult`, `WorkerHeartbeat`, `WorkerGpu`, `WorkerAccelerator`, and the job messages in `WorkerJobMessages`: `StartJob`, `JobStarted`, `JobProgress`, `JobExited`, `PauseJob`, `ResumeJob`, `StopJob`)
  - **Updates** (`Updates/`, namespace `Vora.Transcoding.Updates`): the signed update manifest and its checks for Windows installs (`UpdateManifest`, `UpdateRequest`, `UpdateSignature` with Vora's public key, `UpdateVerifier`, `ReleaseVersion`), shared by the server, the worker and `Vora.Updater`. See `docs/windows-updates.md`.
  - Moved types keep their old namespaces (`Vora.Infrastructure.Transcoding`, `Vora.Infrastructure.Settings`, `Vora.Application.Settings`, …) and sit in folders named after them (`Infrastructure/Transcoding/`), so call sites and log categories did not change; new types use `Vora.Transcoding`. Never leave the same full type name in two assemblies.

- **`/src/Vora.Worker`** — The transcode worker, a console app on `Microsoft.Extensions.Hosting` (settings from environment variables and `--Key=Value`, console logs on stderr). References only `Vora.Transcoding` (which gives it `InternalsVisibleTo`) and the SignalR client. It has `self-test` (`SelfTest/`: GPUs, the server's hardware tests through `HardwareResolver` (`HardwareSurvey`), a real playback transcode through `LocalTranscodeExecutor`, a text or `--json` report), `run` (`Connection/`: `RunSettings`, the same hardware tests, then `ServerConnection` over `SignalRServerLink` to the server's `/hubs/workers`: register, heartbeat, reconnect with backoff, hand jobs back and disconnect on SIGTERM; `Jobs/`: `JobRunner` runs the server's jobs through `LocalTranscodeExecutor` and uploads their segments) and `--version`. It ships as its own image, `vora-transcode-worker`. The server's side is `Vora.Api/Hubs/WorkerHub` and `SignalRWorkerChannel`, `Vora.Api/Endpoints/WorkerJobEndpoints` (segment uploads, the source), `Vora.Application/Workers` (`WorkersOptions`, `IWorkerRegistry`, `WorkerJobs`, `WorkerPlacement`) and `Vora.Infrastructure/Workers` (`TranscodeWorkerWatchdog`, `TranscodeWorkerDispatch`, `WorkerTranscodeExecutor`), all off unless `Workers__Enabled` and a join token are set, and dispatch only with `Workers__Dispatch`. See `docs/distributed-transcoding.md`.
- **`/src/Vora.Updater`** — The update service of a Windows install (`VoraUpdate` for the server, `VoraWorkerUpdate` for the worker; the same program from each product's `updater\` folder). Runs as Local System only when started, checks a signed update from the product's `updates\` folder and starts its installer. References only `Vora.Transcoding` (for `Updates/`) and `System.ServiceProcess.ServiceController`. Not in any Docker image. See `docs/windows-updates.md`.

### Plugin system

- **`/src/Vora.Plugins`** — Single project containing the provider interfaces, the DTOs that cross the plugin boundary, and the built-in provider implementations under `Providers/<Source>/`. External (third-party) plugins are separate `*.dll`s loaded at runtime from `<install>/Plugins/`. See `docs/plugins.md`.

### Frontend

- **`/src/Vora.Web`** — React + TypeScript SPA. Consumes the API exposed by `Vora.Api`. View Model shapes come from `Vora.Application`. See `docs/frontend-conventions.md`.

### Native clients

Each ecosystem gets its own native client rather than a cross-platform renderer: **Swift / SwiftUI** for iOS and tvOS, **Kotlin / Compose (+ Compose for TV)** for Android and Android TV, **BrightScript / SceneGraph** for Roku later. They live in their own repositories and share no source with `Vora.Web` — only contracts: the API surface via OpenAPI codegen (`docs/clients/openapi-codegen.md`) and the visual language via emitted design tokens (`docs/clients/design-tokens.md`), with the primitive behaviour contract in `docs/clients/primitive-specs.md`.

The deciding constraint is TV. React Native's tvOS support is a community fork and MAUI has no tvOS target at all, so a shared renderer would have meant fighting the framework exactly where the experience matters most; SwiftUI focus handling and Compose for TV are first-class on their platforms. The cost is accepted deliberately: a feature ships to one client, is validated, then ported. `Vora.Web` stays the only surface with an admin UI.

Two consequences bind the backend. The OpenAPI document is load-bearing for every client, so operation ids, the ProblemDetails shape and enum-as-string serialization have to be defended at the API layer. And `ThemeManifest` is effectively a cross-language schema — a new token slot means updating the Swift and Kotlin emitters too.

### Infrastructure / orchestration

- **`/docker-compose.dcproj`** — Visual Studio Docker Compose project (startup project).
- **`/docker-compose.yml`** — services, images, networks, volumes.
- **`/src/Vora.Api/Dockerfile`** — the server image (includes FFmpeg) when built without a target. `--target worker` builds the transcode worker image from the same base stage (jellyfin-ffmpeg, GPU drivers) in stages of its own placed before the server's final stage, without the server's build stage or the Six Labors licence; `src/Vora.Worker/worker-entrypoint.sh` is its entrypoint.

## Dependency rules

| Project | Depends on |
| --- | --- |
| `Vora.Domain` | nothing in the solution |
| `Vora.Transcoding` | `Vora.Domain` only (never Application, Infrastructure, EF Core or ImageSharp) |
| `Vora.Worker` | `Vora.Transcoding` only (plus the SignalR client package) |
| `Vora.Updater` | `Vora.Transcoding` only (plus `System.ServiceProcess.ServiceController`) |
| `Vora.Application` | `Vora.Domain`, `Vora.Plugins`, `Vora.Transcoding` |
| `Vora.Infrastructure` | `Vora.Application`, `Vora.Domain`, `Vora.Transcoding` |
| `Vora.Api` | `Vora.Application` (+ `Vora.Infrastructure` for DI wire-up) |
| `Vora.Plugins` | nothing concrete (only `Vora.Domain` if entities are needed) |
| external plugin DLLs | `Vora.Plugins` (+ `Vora.Domain` if needed) |
| `Vora.Web` | independent — talks to `Vora.Api` over HTTP only |

If you ever feel like adding a reference that breaks this graph, stop and restructure.

## Where to put new code

| Kind of change | Where it goes | Register it in |
| --- | --- | --- |
| New API endpoint | `Vora.Api/Endpoints/` | `WebApplicationExtensions.MapVoraEndpoints` |
| New Manager or Service | `Vora.Application` (interface at top of file with impl) | `ServiceRegistrationExtensions.AddVoraManagers` / `AddVoraApplicationServices` |
| New entity or enum | `Vora.Domain` | — |
| New repository | interface in `Vora.Application`, impl in `Vora.Infrastructure` | `ServiceRegistrationExtensions.AddVoraRepositories` |
| New view model for the UI | `Vora.Application` | — |
| New DTO crossing layers | `Vora.Application` | — |
| New Request / Response shape | `Vora.Application` | — |
| New background worker | `Vora.Infrastructure` | `ServiceRegistrationExtensions.AddVoraWorkers` |
| New media or filesystem analyzer | `Vora.Infrastructure` | — |
| New code a transcode worker would also run (FFmpeg arguments, GPU tests, segment files) | `Vora.Transcoding`, namespace `Vora.Transcoding`; anything that needs the database, DI or a session stays in `Vora.Infrastructure` | — |
| New code only the transcode worker runs (its commands, the self-test) | `Vora.Worker` | `WorkerHost.Build` |
| New plugin contract | `Vora.Plugins/Interfaces/` (and supporting DTOs in `Vora.Plugins/Dtos/`) | also add to `PluginLoaderExtensions.PluginProviderInterfaces` |
| New built-in provider | `Vora.Plugins/Providers/<Source>/` | — (the loader discovers it automatically) |
| New external plugin | separate assembly built into `<install>/Plugins/`, references `Vora.Plugins` | — |
| New React component / page / hook | `Vora.Web` (see `docs/frontend-conventions.md` for folder picking) | — |
| New client page that lists media | reuse `MediaCard` + `MediaRow` (rail) or `MediaGrid` (wrapping grid) from `components/Client/Primitives/`. Don't author a new tile or scroller — there is exactly one of each. Per-type caption text goes in `utils/posterCaption.ts`, keyed on the item's `type` | — |
| New client detail page | reuse `DetailHero` (+ `HeroChip`, `HeroCredits`) from `components/Client/Primitives/`. Pass the slots you have data for and omit the rest | — |
| New file produced by a stream session | write it into `TranscoderTempDirectory` named `{transcodeKey}…` (`session.ExtraId ?? session.MediaItemId`), and give it an extension the HLS route allows. The route authorizes by signed filename prefix, so any other name is unreachable; a name ending `_<integer>` is read as an HLS segment. See `docs/streaming.md` | — |
| New subtitle source (a provider, a sidecar format, a new codec) | `Vora.Plugins/Interfaces/ISubtitleSearchProvider` for an online source; `Vora.Application/Subtitles/` for discovery and orchestration; `Vora.Infrastructure/Transcoding/FFmpegSubtitleExtractionService` for anything that shells out. A new **image** codec must be added to `BestPathDecisionManager.IsImageSubtitleCodec` **and** `Vora.Web/src/utils/subtitleKind.ts` — `SubtitleCodecParityTests` enforces it. See `docs/subtitles.md` | — |
| New SignalR notification | method on `IClientNotifier` in `Vora.Application.Analysis`, then implement in `SignalRClientNotifier` (`Vora.Api/Hubs/`) | — |
| New feature toggle | add a `bool EnableX` to `ServerSetting`, mirror in `FeatureFlagsVM` + `UpdateFeatureFlagsRequest`, add to `FeatureGate` enum and `RequireFeatureFilter`, mirror in `FeatureFlagsVM` on the frontend, then gate the relevant endpoints with `.RequireFeature(FeatureGate.X)` and the nav with `isNavItemEnabled` in `MainLayout.tsx`. If the feature can be switched on but unusable, derive the flag as `toggle && configured` (see `SubtitleSearch`, `LiveTv`, `InternetRadio`) and expose the raw toggle separately for the admin switch | run `add-migration AddXFeatureToggle` |
| New email template | add an enum value to `Vora.Domain.Enums.EmailTemplateKey`; add three files under `Vora.Application/Email/Templates/` (`<Key>.subject.txt`, `.html`, `.txt`); mark each as `<EmbeddedResource>` in `Vora.Application.csproj`; add a variable list to `EmailTemplateVariables.Catalog`; add display name + description to `EmailTemplateManager.Metadata`. Send via `IEmailService.SendAsync(new EmailMessage { ... })`. See `docs/email.md`. | — |
| New email transport (e.g. SendGrid plugin) | implement `Vora.Application.Email.IEmailTransport`. The default impl is `SmtpEmailTransport` in `Vora.Infrastructure/Email/`. | replace registration in `AddVoraEmail` inside `ServiceRegistrationExtensions` |
| New admin feature page | `pages/Admin/Features/<Name>Page.tsx` — use `FeatureToggle` + `FeaturePluginList` from `components/Admin/Features/`. Add the route in `App.tsx` (mirror under `/admin/server/:serverId/...`) and **one entry** in `components/Admin/Shell/adminNavData.tsx` (the sidebar AND the Cmd-K palette both consume that list) | — |
| New admin sidebar / palette entry | `components/Admin/Shell/adminNavData.tsx` — single source of truth for both `SidebarV2` and `SearchPalette`. Set `section`, `icon`, optional `keywords` for palette fuzzy-match, optional `requires: 'ai'` runtime gate | — |
| New built-in admin theme | `Vora.Web/src/theme/themes/<id>.ts`, listed in `theme/builtInAdminThemes.ts`, **and** the same values in `Vora.Application/Themes/BuiltIn/<id>/manifest.json` with an entry in `ThemeRegistry` and `BuiltInThemes.Ids`. Admins make their own under Appearance (see `docs/admin-theme-bundles.md`) | — |

## Type naming and folder rules in `Vora.Application`

These four kinds of types each live in their own folder and are never mixed:

| Suffix | Purpose | Example |
| --- | --- | --- |
| `*VM` | View Model returned from API endpoints | `UserVM`, `VideoLibraryVM` |
| `*Dto` | Moving data between layers internally | `UserDto` |
| `*Request` | Inbound API request body | `CreateUserRequest` |
| `*Response` | Outbound API response when a VM alone isn't the right shape | `CreateUserResponse` |

Don't reuse one as another — e.g. never return a `*Dto` from an endpoint, return a `*VM` or a `*Response`.

## Installing the web app

A browser can install Vora as an app (a PWA): Chrome on Android adds it to the app drawer, and Chrome and Edge on a computer open it in its own window.

- **`public/manifest.webmanifest`**: the name, `start_url` and `scope` `/`, `display: standalone`, the Cinema template's canvas `#08080b` as the theme and splash colour, and the icons. `index.html` links it, with `theme-color` and an `apple-touch-icon` for iPhone and iPad.
- **Icons** in `public/icons/`: `vora-192.png` / `vora-512.png` (the favicon's rounded tile, transparent corners), `vora-maskable-192.png` / `vora-maskable-512.png` and `apple-touch-icon.png` (full-bleed, the V inside Android's safe zone, because the system cuts its own shape), drawn from `vora-app-icon.svg` and `vora-app-icon-maskable.svg`. Android needs PNGs. After changing an SVG, render the PNGs again at the same sizes (headless Edge or Chrome screenshots of the SVG work).
- **`public/sw.js`** caches nothing. Every page load goes to the server, so an updated server is never answered with an old copy of the app (the stale-tab problem in `WebClientFileCaching` would come back with a caching worker). It answers only a page load that can't reach the server, with a page that says so; API calls, artwork and video don't pass through it. `utils/serviceWorker.ts` registers it immediately at startup, in a production build on a secure origin only, without depending on a future page-load event. Registration failures include the browser's actual error in the console.
- **Reverse-proxy authentication**: the manifest link uses `crossorigin="use-credentials"` so its request includes the same-origin proxy session cookie. Without this, a signed-in page can load while its manifest gets a login redirect or 401. The proxy must also serve `/sw.js` as JavaScript and `/icons/*` as images, not login HTML; a service-worker script request cannot follow a login redirect. Compare the Manifest and Service Workers sections in browser DevTools if installation is unavailable.
- **Page files end in `.mjs`** (`vite.config.ts`), not `.js`. Nginx Proxy Manager's "Cache Assets" keeps any answer for a `.js` address for 30 minutes, a 502 during a restart included, so a page whose file was asked for at that moment stayed broken for everyone. The stylesheet and fonts still match its rule: there is one stylesheet, asked for right after `index.html`, and a font that is missing falls back.
- **HTTPS is required.** Browsers install, and run a service worker, only on a secure origin. A server reached at `http://192.168.x.x:port` can't be installed (Chrome on Android offers only a home-screen shortcut that opens a browser tab); the HTTPS reverse-proxy address can, with a trusted certificate.
- The API serves `sw.js` and the manifest `no-cache` like `index.html` (`WebClientFileCaching`), and the manifest as `application/manifest+json`. Each server address installs as its own app. In an installed window on a computer there is no browser Back button; Android's back gesture works as in the browser.

## Build & run

This solution is run from Visual Studio 2026 — there is no CLI build to invoke from outside.

1. If `Vora.Web` isn't already running, open a terminal in `/src/Vora.Web` and run `npm run dev`.
2. In Visual Studio, set `docker-compose.dcproj` as the startup project and run it.

The API **always** runs in Docker (FFmpeg lives inside the container). Don't try to run `Vora.Api` natively.

Ports are baked into the project configs — don't override them.

The image serves the built `Vora.Web` from `wwwroot`, with `MapFallbackToFile("index.html")` for client routes. `WebClientFileCaching` makes the browser check `index.html` with the server on every load (`no-cache`) and keep the hashed files under `assets/` for a year (`immutable`), so a tab picks up a new build on its next load. An old page file is a plain 404, which the client answers by reloading once (`docs/frontend-conventions.md`).

### Six Labors licence

ImageSharp 4 and ImageSharp.Drawing 3 (poster overlays, the resized artwork cache) check a Six Labors licence when they compile: a Debug build only warns, a **Release build fails** without one. The runtime needs nothing.

- **Locally:** keep `sixlabors.lic` at the repo root. It is gitignored. `Directory.Build.props` sets `SixLaborsLicenseFile` to it when present, and a local image build copies it into the build stage only (the final image takes just the publish output).
- **CI:** the `SIXLABORS_LICENSE_KEY` secret (set for Actions **and** Dependabot) is the `SixLaborsLicenseKey` environment variable of the test jobs. The image builds pass it as the BuildKit secret `sixlabors_license`, which the Dockerfile's build and publish steps mount at `/src/sixlabors.lic`, so it is never written to a layer.
- **Never commit it.** The licence is the project's: a fork, or a contributor building in Release, needs their own (free Community licences for open-source projects at licensing.sixlabors.com). Pull requests from forks don't get the secret, so `pr-checks.yml` builds and tests them in Debug, where the missing licence is only a warning, and says so in a notice; `main` is still tested in Release after the merge.
- **Renewing:** replace the file and update both secrets (`gh secret set SIXLABORS_LICENSE_KEY < sixlabors.lic`, and again with `--app dependabot`).
