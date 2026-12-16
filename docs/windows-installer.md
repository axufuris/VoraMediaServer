# Windows installer (planned)

**Status: being built; no installer yet.** Written 2026-12-01; reviewed against the code and re-planned on 2026-12-15 (the worker installer added, the update hand-off and service accounts redesigned, stale code references fixed). Steps 1 to 6 of *Order of work* are done (2026-12-16): the server and the worker run as Windows services when someone sets them up by hand, the bundle of PostgreSQL, pgvector, ffmpeg and the other tools is built and checked in CI, and every test runs on Windows, but there is nothing to download and install yet. Companion docs: [`windows-worker.md`](windows-worker.md) (transcode worker installer), [`windows-hardware.md`](windows-hardware.md) (GPU transcoding, shared by both), [`windows-updates.md`](windows-updates.md) (self-update), [`windows-file-names.md`](windows-file-names.md) (file-name audit, done).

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
- **Verify:** a virtual account's read access to a typical `D:\Media`, and QSV and AMF from session 0 under it. NVENC from session 0 under a virtual account passed in step 4 (*Services test*).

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
| `/transcode` default in `ServerSetting`, `ServerSettingsVM`, `SystemSettingsManager`, `StreamManager`, `IptvManager`, `FFmpegTranscodeService`, `DvrPlaybackEndpoints`, `TimeshiftJanitorWorker`, `TranscodeJanitorWorker` | **Done (step 3):** one `TranscodeFolder` helper (`Vora.Application.Settings`); Linux returns `/transcode` and uses a set folder as it is. The initial migration seeds `/transcode` and **cannot be edited**, so on Windows the helper maps that seeded value, like an unset one, to `ProgramData\Vora\transcode` when read. |
| ffmpeg, ffprobe, comskip, fpcalc and nvidia-smi started by bare name (about 25 call sites, all through `ArgumentList`, so quoting is already right) | **Done (step 3):** one `ToolPaths` helper (`Vora.Transcoding`): the bare names on Linux, `tools\*.exe` beside the app on Windows when it is there. Not a `PATH` change. nvidia-smi stays a bare name: Windows looks in `System32`, where the driver puts it, before `PATH`. |
| `Program.cs` | **Done (step 4):** `VoraHostOptions.For(args)` sets `ContentRootPath = AppContext.BaseDirectory` when `WindowsServiceHelpers.IsWindowsService()` (a service starts in `System32`, and `appsettings*.json` and `wwwroot` load from the content root; it cannot be changed after the builder exists). `AddVoraWindowsHosting` adds `AddWindowsService()` (service name `Vora`; a no-op outside a service), and on Windows sends warnings and errors to the Event Log under the source `Vora` when running as a service. **Done (step 3):** when `Vora:ConfigFile` is set, `AddVoraConfigFile` adds that JSON file ahead of the plain environment variables, so environment variables and the command line still override it, as they do `appsettings.json`; a missing file stops startup. Docker never sets it. |
| every `Process.Start` | **Done (step 4), no per-site change.** `ChildProcessJob` (`Vora.Transcoding/Hosting`), called by `StartupTaskExtensions` before migrating and by the worker before it connects: on Windows it first ends any ffmpeg, ffprobe, comskip or fpcalc still running from its own `tools\` (left by a crash), then puts the process in a job object with `KILL_ON_JOB_CLOSE`; children join it automatically, so every one of them dies if the service dies. A failure is a warning, never a stop. The update service will be started through the service manager, so it is outside the job. |
| keep-awake | **Done (step 4):** a power request (`PowerCreateRequest` + `PowerSetRequest(PowerRequestSystemRequired)`, `SleepBlocker`), checked every 30 s by `KeepAwake`: the server holds it while the job object has children or a stream has pinged in the last 2 minutes (`WindowsKeepAwakeWorker`, registered on Windows only), the worker while it has children. It shows in `powercfg /requests` as *Vora is streaming, recording or transcoding.*, and is released when idle and at stop. A power request belongs to the process, unlike `SetThreadExecutionState`, which belongs to a thread. It keeps the PC from sleeping on its own timer; closing a laptop lid or choosing Sleep still sleeps. |
| `StartupTaskExtensions.MigrateDatabaseAsync` | **Done (step 3):** waits up to 60 s for the database before migrating (`DatabaseStartupWait`, one warning, a try every 2 s), then migrates as before, so a database that never comes still logs "Aborting startup." with the real error. Before, it exited at once; Docker hid that behind `restart: unless-stopped`, but a Windows service that starts before `VoraPostgres` accepts connections would burn its recovery restarts. |
| `ServiceRegistrationExtensions` (`AddVoraBackups`, `AddVoraLogging`, `AddVoraEmail`) | **Done (step 3):** they, and `LogFileSink` at start, create their folders through `StorageFolderCheck.TryCreate`, so an unwritable folder no longer stops the server before it can log why; the startup storage check then logs it and raises the admin notice, as for every other storage folder. |
| `StorageRoots` | unchanged: unset folders resolve beside the configured ones, else to `<app folder>\data`, which is read-only under Program Files. The installer sets every `StoragePaths:*`, and the startup write check walks them. |
| `FileSystemBrowserService` | **Done (step 4):** on Windows `DiscoverMountRoots` returns `BrowsableDrives.OnThisMachine()` (ready fixed, network and removable drives from `DriveInfo`, labelled like Explorer: `Media (D:)`, else *Local Disk*, *Network Drive*, *Removable Disk*), a drive root is allowed as a configured root (`D:\` is where many people keep media), and root matching is case-insensitive. `FileSystemBrowser:AllowedRoots` keeps working as the override. Linux unchanged. |
| library and part paths | **Done (step 4):** the spike stored a library folder typed as `D:/Media` and its files as `D:/Media\Movies\x.mkv`. On Windows, `LibraryFolders.Normalize` (`LibraryManager` create and update) turns `/` into `\`, collapses doubled separators but keeps a UNC `\\` start, makes `D:` into `D:\` and drops a trailing `\`, so every stored path uses `\`. Not `Path.GetFullPath`, which would resolve a relative path against `System32`. Linux keeps the folders as typed. |
| `NativeFolderWatcherProvider` (`Vora.Plugins/Providers/Local`) | **Done (step 4):** on Windows only, a 64 KB `InternalBufferSize` and an `Error` handler that logs a warning and asks for one reconcile of that library 5 s later (several overflows in a burst make one reconcile). The default 8 KB buffer overflows on a burst of copies and the loss was silent. The callback is a new `StartWatching` overload on `IFolderWatcherProvider` with a default body, so other watcher plugins need no change; `FolderWatcherService` passes its `ReconcileLibraryAsync`. Linux has the same silent loss under `native_watcher` (not the default, `polling_watcher` is); fixing it there is a separate, Docker-visible change. |
| `HostEnvironmentDetector`, `GpuDeviceDiscovery`, `HardwareResolver`, `HardwareArguments`, `HardwareProbe`, `HardwareCapabilityService`, `HardwareAccelerationType` | see [`windows-hardware.md`](windows-hardware.md) |
| `CLAUDE.md` | "The API always runs in Docker. Don't run `Vora.Api` natively" becomes "Docker first; Windows is a supported install", once the installer ships |

Already fine: the webhook path resolver splits on both separators and is case-insensitive on Windows; time zones convert Windows ids to IANA (`StreamHistoryProjection`); image subtitles burn in through `overlay` with external subtitles as a second `-i`, and no filter embeds a file path, so there is no filtergraph path escaping; HLS and segment paths are plain arguments; `Path.GetTempPath()` users follow the service's `TEMP`; the DVR folder already resolves through `StorageRoots.IptvDvr`; DataProtection keys are plain files, not DPAPI-bound, so they move between hosts.

## Effect on Docker

- **Images:** the same files plus the `Microsoft.Extensions.Hosting.WindowsServices` assemblies (well under 1 MB, never loaded on Linux). The Windows code paths compile into the same DLLs and are skipped by `OperatingSystem.IsWindows()` or `WindowsServiceHelpers.IsWindowsService()`.
- **Behaviour:** one deliberate change. A server whose database is not ready at start waits up to 60 s instead of exiting for Docker to restart it. Same outcome, fewer restarts in the log.
- **Settings:** `GET /api/settings/hardware` gains the list of types the host can drive; in Docker it is today's list, so the picker shows the same choices.
- **Workers:** a Docker worker of the wrong version is refused at connect instead of at registration, with the same reason and exit code ([`windows-worker.md`](windows-worker.md)).
- **Plugins:** `IFolderWatcherProvider` gains a `StartWatching` overload with a default body, so a watcher plugin built against the old interface still loads and works.
- Nothing else: no change to the entrypoints, environment variables, ports, paths, logs or release workflow.

## CI and release

- **Done (step 6):** `installer/windows/dependencies.json` pins every bundled component with its address and SHA-256: PostgreSQL (EDB's binaries zip, version with EDB's build number, `16.16-4`), pgvector (tag **and** commit), jellyfin-ffmpeg (`portable_win64-clang-gpl`), comskip (the author's Windows zip from kaashoek.com; its GitHub has no release files), chromaprint's `fpcalc`, the VC++ runtime (the versioned address `aka.ms/vs/17/release/vc_redist.x64.exe` leads to) and Inno Setup. Each entry also carries its licence and source address, for the notices.
- **The bundle** (`installer/windows/`, PowerShell 7): `build-bundle.ps1` downloads each file into `out\downloads` (kept by hash), refuses any whose SHA-256 differs, and lays out `out\bundle`: `tools\` (`ffmpeg.exe`, `ffprobe.exe`, `fpcalc.exe`, `comskip.exe`), `postgres\` (EDB's `bin`, `lib`, `share` without pgAdmin, StackBuilder and the docs, with pgvector built by MSVC from the pinned commit and installed into it; headers and import libraries dropped after), `redist\VC_redist.x64.exe`, `licenses\` and `bundle.json` (versions and the manifest's hash). About 294 MB. It needs Visual Studio's C++ x64 tools and git. `test-bundle.ps1` checks it: every tool is x64; ffmpeg and ffprobe are the pinned jellyfin build (`-Jellyfin`, which is how Vora recognises it); `-hwaccels` lists cuda, d3d11va and qsv, `-encoders` the NVENC, QSV and AMF H.264/HEVC encoders, `-filters` the ones Vora's pipelines use; `fpcalc` and `postgres` report the pinned versions; and a throwaway cluster loads `vector` (the pinned version, a real cosine distance) and `pg_trgm`. `start-postgres.ps1` makes such a cluster (UTF-8, `en-US`, scram-sha-256, `127.0.0.1` only) and `test-server.ps1` builds and runs every test against it with the bundled tools first on `PATH`, one test project at a time (run together, the API tests' in-process worker, which tests a real GPU when the machine has one, missed its 15 s to register beside the Infrastructure tests' ffmpeg runs; alone, every one passes).
- **`windows-dependencies.yml`** (Mondays, or by hand): `update-dependencies.ps1` looks for newer releases (EDB build numbers and minors of the pinned PostgreSQL major by probing their addresses; pgvector tags; jellyfin-ffmpeg releases of the same major; chromaprint's latest; comskip's file list; where `aka.ms` now points; Inno Setup 6 on its download page), downloads and hashes each, and rewrites the manifest. When something changed it builds and checks the bundle, runs the tests, force-pushes the `windows-dependencies` branch and opens or updates the issue *Windows dependency updates* with what changed, whether it passed and a link to open the pull request. It does not open the pull request: one opened with the workflow's token runs no checks (Backend and Web are required on `main`), and the repository does not let Actions open pull requests. Dependabot cannot read a downloaded zip.
- **`windows-installer.yml`, done for the worker (step 7c):** on a published release, or run by hand on its tag (`gh workflow run windows-installer.yml --ref vX.Y.Z`), the *Build* job (Windows, no secrets) restores or builds the bundle, builds `Vora-Worker-Setup-X.Y.Z.exe` with the tag's version and commit, and keeps the installers as an artifact; the *Sign and attach* job (Ubuntu, the `windows-release` environment) signs the manifest with `sign-manifest.ps1` and attaches the installer, the manifest, its `.sig` and `SHA256SUMS-windows.txt` to the release. Run by hand on `main`, it is a trial build (`0.0.<run>`) with nothing signed or attached. The environment admits `v*` tags only and a run uses the workflow as it is at the tag, so a workflow broken at a release's tag is fixed by the next release; the trial build on `main` is there to catch that first. The plan for both installers: self-contained publishes of `Vora.Api` and `Vora.Worker` with the same `VORA_VERSION` / `VORA_COMMIT` the Docker build uses (so `ServerVersion` and `WorkerVersion` match it exactly), assemble, build both installers, write and sign one update manifest per product, attach `Vora-Server-Setup-X.Y.Z.exe`, `Vora-Worker-Setup-X.Y.Z.exe`, the manifests, their signatures and `SHA256SUMS` to the **same** GitHub release the Docker images come from. Separate workflow, so it cannot fail `deploy-prod.yml`; a release whose Windows job fails is fixed by re-running it, and Windows users simply see the update later.
- **PR checks, done (step 6):** the *Windows* job in `pr-checks.yml` (`windows-2025`) restores the bundle from the Actions cache, keyed on the manifest and the build scripts, or builds it; runs `test-bundle.ps1`; and runs `test-server.ps1`, every test against the bundled Postgres and jellyfin-ffmpeg. GitHub service containers are Linux-only, which is why it starts Postgres itself. It is not a required check yet and becomes one once it has been reliably green, so a flaky Windows runner never blocks a Docker fix.
- **What running the tests on Windows found (step 6):** ffmpeg's HLS muxer finds the folder for an fMP4 init segment by the last `/` only, so with `\` paths it wrote `init.mp4` into its working folder (`System32` for a service) and Apple players got no HEVC over fMP4. `MuxerPath.For` hands it `/` paths on Windows (`FragmentedMp4Segments`). The other failures were tests that assumed Linux paths: `/transcode` as the default, `/media/...` folders that Windows stores as `\media\...`, and jellyfin-ffmpeg found only at its Linux path.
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
3. ~~The no-behaviour-change seam~~: `TranscodeFolder`, `ToolPaths`, the config-file hook, the DB wait, guarded folder creation, tests pinning Linux. **Done** (#480).
4. ~~Windows runtime, shared~~: service hosting and the content root for server and worker, the job object, keep-awake while transcoding, folder browser, watcher, library path normalising. **Done**; tested as services below.
5. ~~NVIDIA on Windows~~ in `Vora.Transcoding` and host-supported types in the hardware settings ([`windows-hardware.md`](windows-hardware.md)). **Done**, proved on an RTX 5080; `Amf = 6` and DXGI moved to step 10.
6. ~~Dependency bundle, `windows-dependencies.yml`, the Windows PR job~~. **Done** (*CI and release*).
7. ~~Worker installer~~, the release workflow, the signing key, the update service and follow-the-server ([`windows-worker.md`](windows-worker.md)). **Done:** the worker's version and protocol checked at connect (409 with the server's version) and mapped paths with `\` on Windows (#486); the signing key, the verifier and the update service (`Vora.Updater`, #487); the worker installer, its setup commands and the release workflow (step 7c); follow-the-server, a refused worker installing the server's version itself (step 7d).
8. Server installer.
9. Server updates ([`windows-updates.md`](windows-updates.md)).
10. Intel and AMD: DXGI discovery and the adapter kind, `Amf = 6`, the Quick Sync and AMF pipelines, added to Windows' supported types; proved on real hardware; drop the beta label when the exit criteria pass.
11. Docs, the site's Install page, README, setup guide wording, release notes.

## Spike results (2026-12-16)

Run on Windows 11 with an RTX 5080, from a folder, without installing anything: `win-x64` publishes of the server and the worker, the EDB PostgreSQL 16.16 zip, pgvector 1.0.0 built with MSVC (`nmake /F Makefile.win` with `PGROOT` set, from a VS x64 prompt) and the jellyfin-ffmpeg 7.1.4-3 Windows portable.

- **Worked:** every migration, including the `vector` and `pg_trgm` extensions; the web app; NVIDIA found by Auto and passing **Test hardware** (NVENC and the 10-bit HEVC test); a scan of a library on a Windows path; a CUDA decode and NVENC encode to HLS that played in the browser; the worker's self-test, registration and a transcode the server dispatched to it, its segments uploaded back.
- **Broke as this plan expected:** the server had to be started from its own folder (content root, step 4); the transcode folder became `C:\transcode` (fixed in step 3); the folder browser showed no roots (step 4); jellyfin-ffmpeg is not recognised as such on Windows, so there is no HDR tone mapping and no throttling (step 5).
- **New:** library and part paths stored with mixed separators (above, step 4).
- **Seen, not relied on:** killing the server ended its ffmpeg within 4 s, through the broken pipe. The job object stays: a child that is not writing to the server would not notice.
- **Not run in the spike:** the services themselves, virtual accounts, and the GPU from session 0. Run in step 4, below.

## Services test (step 4, 2026-12-16)

Same PC, elevated, the step 4 code published `win-x64` into a folder and registered by hand with `sc.exe`: `Vora`, `VoraPostgres` and `VoraWorker`, each under its own virtual account (`NT SERVICE\Vora`, …), recovery set to restart. Media and settings under `ProgramData`.

- **Worked:** the web app loaded with the service started in `System32` (content root); `Vora:ConfigFile` read; every migration, pgvector included; **Test hardware** passed NVENC and the 10-bit HEVC test **from session 0** under the virtual account; a library scan; a transcode with `-hwaccel cuda` and `h264_nvenc` from `tools\ffmpeg.exe`; the power request listed by `powercfg /requests` while it ran and gone after; warnings in the Event Log under `Vora`; a clean stop exiting 0.
- **Job object:** killing `Vora.Api.exe` ended its ffmpeg within a second, and recovery restarted the service.
- **Worker as a service:** read `worker.json`, passed NVENC from session 0, registered and took a dispatched transcode, segments uploaded back. Killing it ended its ffmpeg and the server took the stream over with its own ffmpeg within a second; recovery restarted it. A broken `worker.json` wrote the reason to the Event Log and stopped the service with exit 0, with no restart loop.
- **For the installer:** a fresh database's transcode folder resolves to `C:\ProgramData\Vora\transcode`, which the service then creates with the ACL it inherits from `ProgramData`. The installer must create every data folder itself with the ACL in *What the server installer lays down*.
- **Still to test:** a user account instead of a virtual account, media on a UNC share, Intel and AMD, a clean VM. All of them need the installer or other hardware.

## Known gaps and open questions

- **Docker to Windows.** A backup restores by identity, but the "found by file first" step fails because paths differ (`/media/movies/x.mkv` against `D:\Movies\x.mkv`), and restore warns about library folders it cannot see. Test it; a path-prefix remap at restore may be worth adding.
- **Sleep.** A PC that sleeps stops DVR and streams. The keep-awake power request (step 4) stops the idle timer while Vora is busy, but a scheduled recording on a PC that is already asleep does not wake it. Say in the docs that a server PC should not sleep.
- **SmartScreen.** An unsigned download from a browser shows *Windows protected your PC*; the Install page must show the *More info → Run anyway* step. Updates the service downloads carry no mark of the web and do not prompt. Free code signing for open-source projects (SignPath Foundation, for one) is worth a look later; it does not change this plan.
- **Intel and AMD tone mapping on the GPU** may start as CPU tone mapping.
- **Who tests Intel and AMD?** Needs real machines or volunteers.
- Antivirus: document Defender exclusions for the transcode, temp and Postgres data folders.
- Setup Guide steps mention Docker volumes and remote access; reword for Windows.
