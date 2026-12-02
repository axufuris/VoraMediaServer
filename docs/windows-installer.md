# Windows installer (planned)

**Status: planned, not built.** Written 2026-12-01 after a review of the code. Nothing here is in the server yet. Companion docs: [`windows-hardware.md`](windows-hardware.md) (GPU transcoding), [`windows-updates.md`](windows-updates.md) (self-update), [`windows-file-names.md`](windows-file-names.md) (file-name audit).

A native Windows install of the server with its own database, for people who will not run Docker. It is a second way to run Vora, not a replacement for the first.

## Principles

1. **Docker first.** Docker stays the primary, documented and best-tested way to run Vora. Every change to shared code is a no-op on Linux and is pinned by a test **before** the Windows code goes in.
2. **Same features.** A Windows install gets what Docker gets, including NVIDIA, Intel and AMD transcoding and DVR. Known gaps are listed at the end.
3. **Windows code lives apart.** `installer/windows/`, its own workflows, `OperatingSystem.IsWindows()` branches beside the Linux ones. A Windows failure never blocks the Docker release.
4. **Unsigned installer.** No Authenticode certificate. Updates are checked with our own key instead.
5. **Beta label** in release notes until Intel and AMD are proven on real hardware.

## Scope

In: Windows x64 (10 22H2, 11, Server 2019 and later; confirm against .NET 10's support list), installer, bundled PostgreSQL + pgvector, ffmpeg, comskip, fpcalc, services, firewall rule, self-update, hardware transcoding.

Out: ARM64; Authenticode signing; a tray app; built-in HTTPS (use a reverse proxy, as in Docker); update notices for Docker; moving a Docker install in place (a backup made on Docker restores by identity, see *Known gaps*).

## What the installer lays down

| Where | What |
|---|---|
| `C:\Program Files\Vora\` | the self-contained `win-x64` publish with `wwwroot`, `tools\` (ffmpeg, ffprobe, fpcalc, comskip), `postgres\` (binaries + pgvector), `updater\`. Read-only to the services. |
| `C:\ProgramData\Vora\config\` | `appsettings.Production.json`: connection string, JWT secret, Kestrel address, every `StoragePaths:*`, `Vora:Install:Kind`. ACL: SYSTEM, Administrators, the service account. |
| `C:\ProgramData\Vora\data\` | what `/app/data` is in Docker. Beside it `transcode\` and `postgres-data\`. |

- **`VoraPostgres`** service (`pg_ctl register`): its own low-privilege account, `127.0.0.1` only, a free port from 54329 up. Never exposed.
- **`Vora`** service: depends on `VoraPostgres`, automatic (delayed) start, recovery set to restart after 5 s, 30 s, 60 s. Default port 8080; the installer checks it is free and offers another.
- **Firewall:** inbound TCP on that port for the Private and Domain profiles. Public is an unticked option (a PC on a "Public" network is the commonest reason clients cannot connect, so say so on the page).
- Start Menu: Open Vora (browser at `http://localhost:PORT`), Open data folder, View logs. Add/Remove Programs entry.
- **Uninstall** removes services, firewall rule and program files; it keeps `ProgramData\Vora` unless the user ticks *Delete my data*.

**Installer tool: Inno Setup** (free, scriptable, silent switches, in-place upgrade by AppId). Check WiX's current licence terms before considering it. The first install generates the JWT secret and the database password; an upgrade never regenerates either (a new JWT secret signs everyone out, a new password locks Vora out of its database).

## The service account

Plex does not run as a service on Windows: it runs as the logged-in user and sees that user's mapped drives; forcing it into a service needs third-party tools and then drive letters stop working ([Plex forum](https://forums.plex.tv/t/pms-as-a-service/53381/1.md)). Jellyfin offers a service and has the same limit ([Jellyfin forum](https://forum.jellyfin.org/printthread.php?tid=9207)). Both tell people to use UNC paths. These are community reports, not official docs.

Vora runs as a service, because a server should start at boot and survive logoff.
- The installer asks *Run Vora as*: **Local System** (default; local drives only) or a named user (installer grants *Log on as a service*).
- Network media needs UNC paths (`\\nas\media`) and an account with rights on the share. A mapped drive letter is invisible to a service.
- When a library folder is unreachable, the error says so and, for a path that starts with a drive letter, suggests the UNC form.
- Postgres always runs under its own account, not Vora's.

## The database

Postgres 16, matching the Docker image's `pg16`; the major version is pinned.
- `vector.dll` is built in CI with MSVC against the pinned major ([pgvector's Windows build](https://sources.debian.org/src/pgvector/0.8.2-1/README.md)) and shipped with the control and SQL files. pgvector is **not optional**: the first migration creates the extension, and recommendations, AI playlists, theme collections and music matching store embeddings.
- `pg_trgm` is a contrib module and must be in the bundle; without it search still works, only slower.
- `initdb` sets the encoding (`UTF8`), a locale and `--auth=scram-sha-256` explicitly, never the Windows defaults. **Check** that sort and search results match Docker (Sort Title ordering, `ILIKE`).
- Postgres and pgvector need the Visual C++ 2015-2022 x64 runtime. The installer checks for it and installs it if missing.
- *Use my own PostgreSQL* is an install option (connection string; pgvector must be present).
- **Verify in the spike:** `initdb` and `pg_ctl` are said to re-launch themselves with a restricted token when run elevated; confirm, because Postgres refuses to run with administrator rights.
- Patch releases of the pinned major arrive through the dependency workflow below. A major upgrade is a separate project (`pg_upgrade`) and is never automatic.

## Changes to existing code

All are no-ops on Linux. Each Linux branch stays byte-identical, and a test pins today's Linux output first.

| Where | Change |
|---|---|
| `/transcode` default in `ServerSetting`, `ServerSettingsVM`, `SystemSettingsManager`, `StreamManager`, `IptvManager`, `FFmpegTranscodeService`, `DvrPlaybackEndpoints`, `TimeshiftJanitorWorker`, `TranscodeJanitorWorker` | one `PlatformPaths` helper; Linux returns `/transcode`. The initial migration seeds `/transcode` and **cannot be edited**, so the helper also maps that seeded value to the Windows default when read. |
| `/app/data/iptv/dvr` in `DvrRecordingService`, `DvrPostProcessingWorker` | same helper |
| `StorageRoots` | unset folders resolve to `<app folder>\data`, which is read-only under Program Files. The installer sets every `StoragePaths:*` explicitly. |
| `Program.cs` | `UseWindowsService()` (no-op outside a service); on Windows, prepend `tools\` to `PATH` and log which `ffmpeg.exe` resolved |
| `StartupTaskExtensions` | wait up to 60 s for the database before migrating. Today a database that is not ready **aborts startup**; Docker hides that behind `restart: unless-stopped`. Harmless for Docker too. |
| `FileSystemBrowserService` | a Windows branch beside `DiscoverMountRoots` (it reads `/proc/self/mountinfo`, so it finds nothing on Windows); decide whether `D:\` may be a root (drive roots are refused today) |
| `HostEnvironmentDetector`, `GpuDeviceDiscovery`, `HardwareArguments`, `HardwareProbe`, `HardwareCapabilityService`, `HardwareAccelerationType` | see [`windows-hardware.md`](windows-hardware.md) |
| `NativeFolderWatcher` | larger `InternalBufferSize` and an `Error` handler that queues a reconcile scan (the default 8 KB buffer overflows on bursts and the loss is silent) |
| `ProcessExtensions` and every `Process.Start` | a Windows job object (`KILL_ON_JOB_CLOSE`) so ffmpeg children die with the service; kill stray `ffmpeg.exe` from our `tools\` at startup |
| `CLAUDE.md` | "The API always runs in Docker. Don't run `Vora.Api` natively" becomes "Docker first; Windows is a supported install", plus links to these docs |

Already fine: the webhook path resolver handles both separators and is case-insensitive on Windows; time zones convert Windows ids to IANA (`StreamHistoryProjection`); no mDNS or UDP discovery exists, so only one TCP port is needed; external subtitles go in as a second `-i`, so no filter-path escaping is involved; the HLS and segment paths are plain output arguments.

## CI and release

- `installer/windows/dependencies.json` pins every bundled component with its SHA-256: PostgreSQL, pgvector, jellyfin-ffmpeg (Windows portable), comskip, chromaprint (`fpcalc`), the VC++ runtime.
- **`windows-dependencies.yml`** (weekly): looks for new patch releases of each component, builds the bundle, runs the tests against it and opens a PR bumping the manifest. This is how Postgres and ffmpeg stay patched without hand work. Dependabot cannot read a downloaded zip.
- **`windows-installer.yml`** (on a published release): self-contained publish, assemble, build the installer, sign the update manifest, attach `Vora-Server-Setup-X.Y.Z.exe`, `update-manifest.json`, its signature and `SHA256SUMS` to the **same** GitHub release the Docker image comes from. Separate workflow, so it cannot fail `deploy-prod.yml`.
- **PR checks:** a `windows-latest` job builds and runs the tests. GitHub service containers are Linux-only, so this job starts the **bundled** Postgres itself and sets `VORA_TEST_POSTGRES`; that also tests the bundle. FFmpeg comes from the same Windows portable build.
- The server repo is public, so Actions minutes are not the constraint they are on the private client repos.
- The Six Labors licence comes from the same secret as the Docker build. A release build needs it.
- Notices: add to `THIRD-PARTY-NOTICES`, with a source offer for the GPL components; list the bundled versions in the release notes.
- The zero-advisories rule applies to the bundle: check the pinned components before a release, as for npm and NuGet.

## Testing

Clean VMs (Windows 10, 11, Server 2022): install; upgrade from N-1; uninstall and reinstall keeping data; Local System and a user account; media on a UNC share and on a second local drive; port 8080 taken; an existing Postgres on 5432; a non-ASCII user name and install path; reboot and start order; sleep and resume; Defender on; low disk. Hardware: see [`windows-hardware.md`](windows-hardware.md).

## Order of work

Each step is its own PR on `main` and merges before the next starts (no stacked PRs).

1. **Spike** (throwaway): `win-x64` publish against a bundled Postgres; record what breaks.
2. File-name fixes from [`windows-file-names.md`](windows-file-names.md).
3. The no-behaviour-change seam: `PlatformPaths`, DB wait, tests pinning Linux.
4. Windows runtime: service host, `PATH`, job object, folder browser, watcher.
5. Dependency bundle and `windows-dependencies.yml`.
6. Installer and `windows-installer.yml`.
7. NVIDIA on Windows, then Intel and AMD ([`windows-hardware.md`](windows-hardware.md)).
8. Updates ([`windows-updates.md`](windows-updates.md)).
9. Docs, the site's Install page, README, setup guide wording, release notes.

## Known gaps and open questions

- **Docker to Windows.** A backup restores by identity, but the "found by file first" step fails because paths differ (`/media/movies/x.mkv` against `D:\Movies\x.mkv`). Test it; a path-prefix remap may be worth adding.
- **Sleep.** A PC that sleeps stops DVR and streams. Consider `SetThreadExecutionState` while streaming or recording, and say so in the docs.
- **Intel and AMD tone mapping on the GPU** may start as CPU tone mapping.
- **Who tests Intel and AMD?** Needs real machines or volunteers.
- Antivirus: document Defender exclusions for the transcode and Postgres data folders.
- Does `UseWindowsService()` move the content root off `System32`? Confirm; nothing else uses the working directory.
- Setup Guide steps mention Docker volumes and remote access; reword for Windows.
