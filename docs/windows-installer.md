# Windows installer (planned)

**Status: planned, not built.** Written 2026-12-01; reviewed against the code and re-planned on 2026-12-15 (the worker installer added, the update hand-off and service accounts redesigned, stale code references fixed). Nothing here is in the server yet. Companion docs: [`windows-worker.md`](windows-worker.md) (transcode worker installer), [`windows-hardware.md`](windows-hardware.md) (GPU transcoding, shared by both), [`windows-updates.md`](windows-updates.md) (self-update), [`windows-file-names.md`](windows-file-names.md) (file-name audit, done).

A native Windows install of the server with its own database, and of the transcode worker, for people who will not run Docker. It is a second way to run Vora, not a replacement for the first. Linux keeps Docker; a native Linux package is a later, separate project.

## Principles

1. **Docker first, and Docker unchanged.** Docker stays the primary, documented and best-tested way to run Vora. Every change to shared code is a no-op in Docker and is pinned by a test **before** the Windows code goes in. *Effect on Docker* below lists every exception.
2. **Same features.** A Windows install gets what Docker gets, including NVIDIA, Intel and AMD transcoding, DVR and transcode workers. Known gaps are listed at the end.
3. **Windows code lives apart.** `installer/windows/`, its own workflows, Windows branches beside the Linux ones. A Windows failure never blocks the Docker release.
4. **Least privilege.** Every service runs under its own built-in service account, never Local System, except the one-shot update service, which needs it and does nothing else.
5. **Unsigned installer.** No Authenticode certificate. Updates are checked with our own key instead.
6. **Beta label** in release notes until Intel and AMD are proven on real hardware.

## Scope

In: Windows x64 on Windows 11 (23H2 and later) and Windows Server 2019, 2022 and 2025; the server installer, the worker installer, bundled PostgreSQL + pgvector, ffmpeg, comskip, fpcalc, services, firewall rules, self-update, hardware transcoding.

**Windows 10 is out.** .NET 10's support list ([supported-os.md](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md)) names only Windows 10 Enterprise LTSC and IoT editions, not 22H2 Home or Pro, and consumer Windows 10 left support in 2025. The installer refuses older than build 22631 on client Windows, with a message; LTSC users can be added later if anyone asks.

Out: ARM64; Authenticode signing; a tray app; built-in HTTPS (use a reverse proxy, as in Docker); moving a Docker install in place (a backup made on Docker restores by identity, see *Known gaps*); native Linux packages.

## What the server installer lays down

`Vora-Server-Setup-X.Y.Z.exe`.

| Where | What |
|---|---|
| `C:\Program Files\Vora\` | the self-contained `win-x64` publish with `wwwroot`, `tools\` (ffmpeg, ffprobe, fpcalc, comskip), `postgres\` (binaries + pgvector), `updater\`. Read-only to the services. |
| `C:\ProgramData\Vora\config\appsettings.json` | `ConnectionStrings:DefaultConnection`, `Jwt:SecretKey` / `Issuer` / `Audience`, **all thirteen** `StoragePaths:*` (CustomArtwork, OriginalArtworkCache, UserImages, Plugins, VideoThumbnails, Subtitles, Logs, Backups, DataProtection, EpgCache, IptvDvr, Metadata, AudioFingerprints), `Vora:Install:Kind = WindowsInstaller`. ACL: SYSTEM and Administrators full; the `Vora` service account **read only**. |
| `C:\ProgramData\Vora\data\` | what `/app/data` is in Docker, with every storage folder above. Beside it `transcode\`, `temp\`, `postgres-data\`, `updates\`. |

- **`VoraPostgres`** service: runs as `NT SERVICE\VoraPostgres` (a virtual account, full control of `postgres-data\` only), listens on `127.0.0.1` and `::1` only, `pg_hba.conf` allowing those two with `scram-sha-256`, on a free port from 54329 up. Registered with `pg_ctl register` and then given its account with `sc config`, or created by the installer directly with `pg_ctl runservice`; the spike picks one.
- **`Vora`** service: runs as `NT SERVICE\Vora` by default (see *The service account*); depends on `VoraPostgres`; automatic (delayed) start; recovery restarts after 5 s, 30 s, 60 s. Its environment (the service's `Environment` registry value, not secrets) sets `ASPNETCORE_HTTP_PORTS` (default 8080; the installer checks it is free and offers another), `TEMP` / `TMP` (`ProgramData\Vora\temp`) and `Vora__ConfigFile`. The HTTP port goes there, not into Kestrel's `Urls` or `Endpoints`, because LAN discovery reads its reply's port from `ASPNETCORE_HTTP_PORTS` / `HTTP_PORTS` only (`LanDiscoveryResponder.HttpPort`), exactly as in Docker.
- **`VoraUpdate`** service: manual start, Local System, runs only to apply a verified update and stops (see [`windows-updates.md`](windows-updates.md)). Its service DACL lets the `Vora` account start it and nothing else.
- **Firewall:** inbound TCP on the HTTP port and **inbound UDP 7360** (LAN discovery, which lets the TV apps and the sign-in QR flow find the server; `LanDiscovery.Port`, on by default through `LanDiscoveryEnabled`), both for the Private and Domain profiles. Public is an unticked option (a PC on a "Public" network is the commonest reason clients cannot connect, so say so on the page).
- Start Menu: Open Vora (browser at `http://localhost:PORT`), Open data folder, View logs. Add/Remove Programs entry.
- **Uninstall** removes the services, firewall rules and program files; it keeps `ProgramData\Vora` unless the user ticks *Delete my data*. A reinstall over kept data reuses its config.

**Installer tool: Inno Setup** (scriptable, silent switches, in-place upgrade by AppId). Its licence allows any use; since 6.5 the author asks commercial users to buy a licence, which Vora, a free server, is not, but if the project ever earns money, buy one. WiX 6 and later is under the Open Source Maintenance Fee for anyone earning over US$10,000 a year, so it is not the better free choice it once was. Pin the Inno Setup version in the workflow.

The first install generates the JWT secret (64 random bytes) and the database password; an upgrade never regenerates either (a new JWT secret signs everyone out, a new password locks Vora out of its database).

## The service account

Plex does not run as a service on Windows: it runs as the logged-in user and sees that user's mapped drives; forcing it into a service needs third-party tools and then drive letters stop working ([Plex forum](https://forums.plex.tv/t/pms-as-a-service/53381/1.md)). Jellyfin offers a service and has the same limit ([Jellyfin forum](https://forum.jellyfin.org/printthread.php?tid=9207)). Both tell people to use UNC paths. These are community reports, not official docs.

Vora runs as a service, because a server should start at boot and survive logoff. The installer asks *Run Vora as*:
- **Built-in account** (default): `NT SERVICE\Vora`, a virtual account with no password. It can read local drives the Users group can read (the usual for media folders) and write only where the installer granted it. **Changed from the 2026-12-01 draft**, which defaulted to Local System: a media server parses files from the internet and from users, and should not run as the most powerful account on the machine.
- **A user account**: needed only for media on another computer. The installer grants *Log on as a service*. A virtual account reaches the network as the computer's own account, which a home NAS does not know.
- Network media needs UNC paths (`\\nas\media`). A mapped drive letter is invisible to a service. When a library folder is unreachable, the error says so and, for a path that starts with a drive letter, suggests the UNC form.
- Postgres always runs under its own account, not Vora's.
- **Verify in the spike:** a virtual account's read access to a typical `D:\Media`, and NVENC, QSV and AMF from session 0 under it.

## The database

PostgreSQL 16, matching the `pgvector/pgvector:pg16` the README recommends and CI tests against; the major version is pinned. EDB publishes the zip of Windows binaries meant for bundling (16.16 at the time of writing, from [EDB's binaries page](https://www.enterprisedb.com/download-postgresql-binaries)). PostgreSQL 16 is supported until November 2028 ([versioning](https://www.postgresql.org/support/versioning/)); the move to a newer major (`pg_upgrade`, never automatic) must be planned well before then, for Docker and Windows together.
- `vector.dll` is built in CI with MSVC against the pinned major (pgvector's `Makefile.win`) and shipped with its control and SQL files. pgvector is **not optional**: the first migration creates the extension, and recommendations, AI playlists, theme collections and music matching store embeddings.
- `pg_trgm` is a contrib module in the EDB zip; without it search still works, only slower.
- `initdb` sets `--encoding=UTF8`, an explicit locale and `--auth=scram-sha-256`, never the Windows defaults. **Check** that sort and search results match Docker (Sort Title ordering, `ILIKE`).
- Postgres and pgvector need the Visual C++ 2015-2022 x64 runtime. The installer checks for it and installs it if missing.
- *Use my own PostgreSQL* is an install option (connection string; pgvector must be present). Updates then skip the database snapshot (see [`windows-updates.md`](windows-updates.md)) and say so.
- **Verify in the spike:** `initdb` and `pg_ctl` re-launch themselves with a restricted token when run elevated; confirm, because Postgres refuses to run with administrator rights.
- Patch releases of the pinned major arrive through the dependency workflow below.

## Changes to existing code

Each is a no-op in Docker unless *Effect on Docker* says otherwise. A test pins today's Linux behaviour first.

| Where | Change |
|---|---|
| `/transcode` default in `ServerSetting`, `ServerSettingsVM`, `SystemSettingsManager`, `StreamManager`, `IptvManager`, `FFmpegTranscodeService`, `DvrPlaybackEndpoints`, `TimeshiftJanitorWorker`, `TranscodeJanitorWorker` | one `PlatformPaths` helper; Linux returns `/transcode`. The initial migration seeds `/transcode` and **cannot be edited**, so the helper also maps that seeded value to the Windows default when read. |
| ffmpeg, ffprobe, comskip, fpcalc and nvidia-smi started by bare name (about 25 call sites, all through `ArgumentList`, so quoting is already right) | one `ToolPaths` helper: the bare names on Linux, `tools\*.exe` beside the app on Windows (nvidia-smi from `System32`). Not a `PATH` change: Windows looks in the app folder and `System32` before `PATH`, so a stray copy could win. |
| `Program.cs` | when running as a Windows service: `ContentRootPath = AppContext.BaseDirectory` through `WebApplicationOptions` (a service starts in `System32`, and `appsettings*.json` and `wwwroot` load from the content root; it cannot be changed after the builder exists) and `AddWindowsService()`. When `Vora:ConfigFile` is set, add that JSON file. On Windows, one job object for the whole process (below). Docker never sets either. |
| every `Process.Start` | **no per-site change.** At startup on Windows the process puts itself in a job object with `KILL_ON_JOB_CLOSE`; children join it automatically, so every ffmpeg, comskip and fpcalc dies if the service dies. Then it ends any `ffmpeg.exe` still running from its own `tools\`. The update service is started through the service manager, so it is outside the job. |
| `StartupTaskExtensions.MigrateDatabaseAsync` | wait up to 60 s for the database before migrating. Today a database that is not ready logs "Aborting startup." and exits; Docker hides that behind `restart: unless-stopped`, but a Windows service that starts before `VoraPostgres` accepts connections would burn its recovery restarts. |
| `ServiceRegistrationExtensions` (`AddVoraBackups`, `AddVoraLogging`, `AddVoraEmail`) | they call `Directory.CreateDirectory` unguarded at registration, so an unwritable folder stops the server before it can log why. The installer sets every path, but catch and log the failure as `CLAUDE.md` asks of services. |
| `StorageRoots` | unchanged: unset folders resolve beside the configured ones, else to `<app folder>\data`, which is read-only under Program Files. The installer sets every `StoragePaths:*`, and the startup write check walks them. |
| `FileSystemBrowserService` | a Windows branch beside `DiscoverMountRoots` (it reads `/proc/self/mountinfo`, so it finds nothing on Windows): fixed and network drives from `DriveInfo`, drive roots allowed on Windows (refused today; `D:\` is where many people keep media), root matching case-insensitive. `FileSystemBrowser:AllowedRoots` keeps working as the override. |
| `NativeFolderWatcherProvider` (`Vora.Plugins/Providers/Local`) | on Windows only: a 64 KB `InternalBufferSize` and an `Error` handler that asks for a reconcile of that library (a new callback on `IFolderWatcherProvider`, since `ReconcileLibraryAsync` is private to `FolderWatcherService`). The default 8 KB buffer overflows on a burst of copies and the loss is silent. Linux has the same silent loss under `native_watcher` (not the default, `polling_watcher` is); fixing it there is a separate, Docker-visible change. |
| `HostEnvironmentDetector`, `GpuDeviceDiscovery`, `HardwareResolver`, `HardwareArguments`, `HardwareProbe`, `HardwareCapabilityService`, `HardwareAccelerationType` | see [`windows-hardware.md`](windows-hardware.md) |
| `CLAUDE.md` | "The API always runs in Docker. Don't run `Vora.Api` natively" becomes "Docker first; Windows is a supported install", once the installer ships |

Already fine: the webhook path resolver splits on both separators and is case-insensitive on Windows; time zones convert Windows ids to IANA (`StreamHistoryProjection`); image subtitles burn in through `overlay` with external subtitles as a second `-i`, and no filter embeds a file path, so there is no filtergraph path escaping; HLS and segment paths are plain arguments; `Path.GetTempPath()` users follow the service's `TEMP`; the DVR folder already resolves through `StorageRoots.IptvDvr`; DataProtection keys are plain files, not DPAPI-bound, so they move between hosts.

## Effect on Docker

- **Images:** the same files plus the `Microsoft.Extensions.Hosting.WindowsServices` assemblies (well under 1 MB, never loaded on Linux). The Windows code paths compile into the same DLLs and are skipped by `OperatingSystem.IsWindows()` or `WindowsServiceHelpers.IsWindowsService()`.
- **Behaviour:** one deliberate change. A server whose database is not ready at start waits up to 60 s instead of exiting for Docker to restart it. Same outcome, fewer restarts in the log.
- **Settings:** `GET /api/settings/hardware` gains the list of types the host can drive; in Docker it is today's list, so the picker shows the same choices.
- **Workers:** a Docker worker of the wrong version is refused at connect instead of at registration, with the same reason and exit code ([`windows-worker.md`](windows-worker.md)).
- Nothing else: no change to the entrypoints, environment variables, ports, paths, logs or release workflow.

## CI and release

- `installer/windows/dependencies.json` pins every bundled component with its SHA-256: PostgreSQL (EDB zip), pgvector (source tag), jellyfin-ffmpeg (Windows portable), comskip, chromaprint (`fpcalc`), the VC++ runtime, Inno Setup.
- **`windows-dependencies.yml`** (weekly): looks for new patch releases of each component, builds the bundle, checks `ffmpeg -hwaccels` / `-encoders` still list D3D11VA, QSV, AMF and NVENC, runs the tests against it and opens a PR bumping the manifest. Dependabot cannot read a downloaded zip.
- **`windows-installer.yml`** (on a published release): self-contained publishes of `Vora.Api` and `Vora.Worker` with the same `VORA_VERSION` / `VORA_COMMIT` the Docker build uses (so `ServerVersion` and `WorkerVersion` match it exactly), assemble, build both installers, write and sign one update manifest per product, attach `Vora-Server-Setup-X.Y.Z.exe`, `Vora-Worker-Setup-X.Y.Z.exe`, the manifests, their signatures and `SHA256SUMS` to the **same** GitHub release the Docker images come from. Separate workflow, so it cannot fail `deploy-prod.yml`; a release whose Windows job fails is fixed by re-running it, and Windows users simply see the update later.
- **PR checks:** a `windows-latest` job builds and runs the tests. GitHub service containers are Linux-only, so it starts the **bundled** Postgres itself and sets `VORA_TEST_POSTGRES`; that also tests the bundle. It starts as a non-required check and becomes required once it has been reliably green, so a flaky Windows runner never blocks a Docker fix.
- The server repo is public, so Actions minutes are not the constraint they are on the private client repos.
- The Six Labors licence comes from the same secret as the Docker build. A server release build needs it; the worker does not.
- Notices: add to `THIRD-PARTY-NOTICES`, with a source offer for the GPL components (ffmpeg, comskip); list the bundled versions in the release notes.
- The zero-advisories rule applies to the bundle: check the pinned components before a release, as for npm and NuGet.

## Testing

Clean VMs (Windows 11 23H2 and 24H2, Server 2019, 2022 and 2025): install; upgrade from N-1; uninstall and reinstall keeping data; built-in account and a user account; media on a UNC share and on a second local drive; port 8080 taken; an existing Postgres on 5432; a non-ASCII user name and install path; reboot and start order; sleep and resume; Defender on; low disk; a TV app finding the server over UDP 7360 on a Private network and not on Public. Hardware: see [`windows-hardware.md`](windows-hardware.md). Worker: see [`windows-worker.md`](windows-worker.md).

## Order of work

Each step is its own PR on `main` and merges before the next starts (no stacked PRs). The worker comes before the server installer: it is smaller and proves the shared GPU, service, bundle and update pieces first.

1. **Spike** (throwaway): `win-x64` publishes of the server and the worker, the server against a bundled Postgres, both as services under virtual accounts; record what breaks, and settle every *Verify in the spike* item.
2. ~~File-name fixes~~ from [`windows-file-names.md`](windows-file-names.md): **done** (#383, #385, #387).
3. The no-behaviour-change seam: `PlatformPaths`, `ToolPaths`, the config-file and content-root hooks, the DB wait, guarded folder creation, tests pinning Linux.
4. Windows runtime, shared: service hosting for server and worker, the job object, keep-awake while transcoding, folder browser, watcher.
5. NVIDIA on Windows in `Vora.Transcoding`, `Amf = 6`, host-supported types in the hardware settings ([`windows-hardware.md`](windows-hardware.md)).
6. Dependency bundle, `windows-dependencies.yml`, the Windows PR job.
7. **Worker installer**, the release workflow, the signing key, the update service and follow-the-server ([`windows-worker.md`](windows-worker.md)).
8. Server installer.
9. Server updates ([`windows-updates.md`](windows-updates.md)).
10. Intel and AMD on real hardware; drop the beta label when the exit criteria pass.
11. Docs, the site's Install page, README, setup guide wording, release notes.

## Known gaps and open questions

- **Docker to Windows.** A backup restores by identity, but the "found by file first" step fails because paths differ (`/media/movies/x.mkv` against `D:\Movies\x.mkv`), and restore warns about library folders it cannot see. Test it; a path-prefix remap at restore may be worth adding.
- **Sleep.** A PC that sleeps stops DVR and streams. Hold `SetThreadExecutionState(ES_SYSTEM_REQUIRED)` while streaming, recording or transcoding, and say in the docs that a server PC should not sleep.
- **SmartScreen.** An unsigned download from a browser shows *Windows protected your PC*; the Install page must show the *More info → Run anyway* step. Updates the service downloads carry no mark of the web and do not prompt. Free code signing for open-source projects (SignPath Foundation, for one) is worth a look later; it does not change this plan.
- **Intel and AMD tone mapping on the GPU** may start as CPU tone mapping.
- **Who tests Intel and AMD?** Needs real machines or volunteers.
- Antivirus: document Defender exclusions for the transcode, temp and Postgres data folders.
- Setup Guide steps mention Docker volumes and remote access; reword for Windows.
