# Windows transcode worker installer

**Status: built (steps 7a-7d): the installer, its setup commands, the release workflow and following the server's version.** Part of [`windows-installer.md`](windows-installer.md). Written 2026-12-15 against the worker as it is on `main` ([`distributed-transcoding.md`](distributed-transcoding.md)). The rows marked **Done** under *Changes to the worker's code* are in the code. `installer/windows/build-worker-installer.ps1 -Version X.Y.Z` builds `out\installers\Vora-Worker-Setup-X.Y.Z.exe` and its unsigned `update-manifest-worker.json` from `installer/windows/worker/VoraWorker.iss`.

A Windows PC with a GPU (a gaming PC beside an Unraid or Linux server, say) runs the transcode worker as a Windows service instead of through Docker Desktop and WSL2. It does exactly what the worker image does: dials out to a Vora server, runs the transcodes the server sends it, uploads the segments. The server can be a Docker install or a Windows install; the server cannot tell the difference.

## Why it comes first

The worker is the smaller half of the Windows work and tests the riskiest part of it:
- **No database, no web app, no storage folders, no inbound port.** It needs only ffmpeg, its settings and a temp folder.
- **The same GPU code.** GPU discovery, the hardware tests and the ffmpeg arguments live in `Vora.Transcoding`, which the server and the worker share. The Windows branches in [`windows-hardware.md`](windows-hardware.md) are written once and serve both; the worker's `self-test` proves them on a machine without a server install.
- **The same installer, release and update plumbing**, at a fraction of the size.

So the order of work builds the shared pieces with the worker as their first user, then the server installer on top (see *Order of work* in [`windows-installer.md`](windows-installer.md)).

## What the installer lays down

`Vora-Worker-Setup-X.Y.Z.exe`, Inno Setup, a separate product from the server installer (its own AppId), so a PC can hold either or both.

| Where | What |
|---|---|
| `C:\Program Files\Vora Worker\` | single-file self-contained `win-x64` publishes of `Vora.Worker.exe` and `updater\Vora.Updater.exe`, `tools\` (`ffmpeg.exe`, `ffprobe.exe` from the same jellyfin-ffmpeg build the server bundles, and `whisper\` for read-along, which is only offered when it runs: it needs the Visual C++ runtime, which this installer doesn't add), `licenses\` (Vora's AGPL, third-party notices with the ffmpeg source), and `setup\Vora-Worker-Setup.exe`, a copy of the installer for the Start Menu's settings entry. Read-only to the service. |
| `C:\ProgramData\Vora Worker\` | `worker.json` (settings, below), `logs\`, `temp\` (the worker's `Vora:TempDirectory`), `updates\`. Inheritance cut; SYSTEM and Administrators full, `NT SERVICE\VoraWorker` modify (and the named user, if one runs it); `logs\` also readable by Users. |

- **`VoraWorkerUpdate`** service: manual start, Local System, its security descriptor adds start and query for the `VoraWorker` service SID only (`UpdateServiceSecurity`); runs only to install a verified update.
- **`VoraWorker` service:** runs `Vora.Worker.exe run`; automatic (delayed) start; recovery restarts after 5 s, 30 s, 60 s, reset after a day, also on a non-zero exit (`failureflag 1`); `sidtype unrestricted`, so its SID is in the token even under a named user and the ACLs above hold. A bad setting is not a crash: the worker writes the reason and the file to fix to the Event Log and stops with exit 0, so recovery does not restart it (a restart cannot fix it). Started from a console it still exits 2, as in Docker.
- **No firewall rule.** The worker only makes outbound connections (the SignalR hub, segment uploads, sources over HTTP); Windows allows outbound by default. The finish page says so, because people will look for a port to open.
- Start Menu: *Vora Worker settings* (runs the installer copy again: the pages come back with the saved values, a blank token keeps the saved one), *Vora Worker logs*, *Vora Worker self-test* (a console with `self-test`). Add/Remove Programs entry. Uninstall stops and deletes both services, the program files and the update service's working folder (`VoraWorkerUpdate` in `C:\Windows\SystemTemp` or `C:\Windows\Temp`); an interactive uninstall asks whether to delete `ProgramData\Vora Worker` too (default no), a silent one keeps it unless given `/DELETEDATA=1`.

The installer does its work through the worker itself, so the logic is C# with tests rather than Pascal: `Vora.Worker.exe check-server` (the Check button), `write-settings` (merges `Key=Value` lines into `worker.json`'s `Vora` section, keeping other keys; the token from `VORA_SETUP_JOIN_TOKEN`, blank keeps the saved one; validated with the worker's own `RunSettings.Read` before a staged file replaces the old one) and `install-service` (creates or reconfigures both services, the account, *Log on as a service* for a named user through `LsaAddAccountRights`, the folder ACLs, then starts the worker). See `src/Vora.Worker/Setup/`.

## The setup pages

1. **Server:** the server's address (`http://192.168.1.10:8080` or its HTTPS address) and the join token (masked; the server's `Workers__JoinToken`). **Check** runs `check-server`, which registers with no GPUs and no slots and leaves at once (`ServerCheck`, 20 s limit), and shows the answer the worker would get: joined, wrong token, another version (fine, see *Updates*), transcode workers off on the server (a 404 from the hub), unreachable, or too many tries.
2. **This PC:** worker name (default: the computer name), GPU transcode slots (default 2), CPU transcode slots (default 0). **Test this PC** runs `Vora.Worker.exe self-test` and shows its report, so the user sees NVENC (or Quick Sync, AMF) pass before finishing.
3. **Media:** *From the server over the network* (default; no setup, works under any account) or *From a share this PC can reach* with path mappings (`/media => \\nas\media`, one per line), usually with a named account on page 4. The worker already falls back to HTTP when a mapped file is missing or a different size (`JobInputs.Resolve`), so a wrong mapping costs speed, never playback. `JobInputs.Map` joins the mapping's target and the rest of the server's path and, on Windows, turns every `/` of a mapped path into `\` (`/media => //nas/media` and `/media => \\nas\media` both give `\\nas\media\movies\x.mkv`), so the log shows a path people recognise; a path no mapping covers is left as the server sent it.
4. **Run as:** the built-in service account (`NT SERVICE\VoraWorker`, default) or a named user (needed only for share access; the installer grants *Log on as a service*).

The pages write `worker.json`; the join token is in it, which is why the folder's ACL leaves out ordinary users. Setup remembers the pages' values for the next run, never the token or the password.

### Silent install

`Vora-Worker-Setup-X.Y.Z.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SERVER=http://192.168.1.10:8080 /NAME=GAMING-PC /GPU=2 /CPU=0`, with the join token in the environment variable `VORA_SETUP_JOIN_TOKEN`. The token is not a parameter because Inno Setup writes its whole command line into its log. A silent run skips the pages' checks; `write-settings` refuses bad values, and the log says why. Without `/SERVER=` a silent run keeps the settings and the service account it finds, which is how an update installs; on a PC with no settings it sets the services up without starting the worker. A silent run always uses the built-in account on a new install.

## Updates: follow the server

A worker must be **exactly** the server's version: `WorkerCompatibility.WhyRefused` compares the version strings ordinally and refuses any difference. So a Windows worker does not look for "the latest release". It updates to whatever version its server runs:

1. The server's refusal carries its version: in the registration answer's new field `WorkerRegistrationResult.ServerVersion` (nullable; older workers ignore it, the protocol number does not change), and in the `X-Vora-Server-Version` header of the connect-time refusal below. The worker only acts on a refusal from a server that accepted its join token, so a stranger's server cannot steer it.
   - **The version check must not depend on the registration parsing.** Both sides of the hub use `JsonStringEnumConverter`, so a registration holding an enum value the other side lacks (a new `Amf` accelerator, say) fails to deserialize **before** `WhyRefused` runs, and the worker gets a hub error instead of a version refusal it can act on. So the worker also sends its version and protocol in connect headers (`X-Vora-Worker-Version`, `X-Vora-Worker-Protocol`), and `WorkerJoinTokenHandler` compares them (`WorkerCompatibility.WhyRefusedAtConnect`) once the join token has matched, answering **409** with the reason as plain text and its own version in `X-Vora-Server-Version` before any message is read. A wrong token still gets 401 and never learns the version. A missing or unreadable header (an older worker) is let through to the registration check, which stays as the second line. The worker reads the header through `ServerVersionCapture` (`SignalRServerLink.RefusingServerVersion`), and `ServerConnection` logs both versions and exits 1 without retrying.
2. On a version refusal, the worker downloads `update-manifest-worker.json`, its signature and `Vora-Worker-Setup-<that version>.exe` from the release tagged `v<that version>` in the configured repository, checks the signature and the installer's size and SHA-256 (same key and format as [`windows-updates.md`](windows-updates.md)), and starts `VoraWorkerUpdate`, the worker's on-demand update service, which checks it again and installs it ([`windows-updates.md`](windows-updates.md), *The update service*). A downgrade is allowed here, because a server restored to an older version needs matching workers; it is still only ever a release our key signed.
3. The new worker starts and registers. A server update therefore takes Windows workers down for a minute or two; the server runs transcodes itself meanwhile, as it does when no worker is free.

Automatic, not one click: a worker on another version does nothing useful. An admin can turn it off (`Vora:FollowServerVersion=false` in `worker.json`); the worker then logs the refusal and exits 1 as it does today, and the service's recovery starts it again a minute later. Docker workers are unchanged: `docker pull` the image of the server's version.

**How it is built (step 7d):** `ServerConnection.RefusingServerVersion` keeps the version from a 409 at connect or from the registration answer; nothing else sets it, so a wrong token or a full server never starts an update. Only the Windows service acts on it (`WorkerProgram.FollowServerAsync`), through `ServerVersionFollower`:
- the version must be a plain release (`ReleaseVersion`: `1.6.0`, not `1.6.0-dev`), so a development server is never followed;
- it reads `<Vora:UpdateSource>/v<version>/` (default `https://github.com/axufuris/VoraMediaServer/releases/download/`; an `http(s)` mirror can be set), the manifest and signature at most 64 KB each, checks them with `UpdateVerifier` for exactly that version before fetching the installer, and fetches the installer into `updates\` as a `.part` file cut off at the manifest's size, kept only when its size and SHA-256 match (an installer already there and matching is not fetched again);
- it writes the manifest, its `.sig` and `request.json` beside it, notes the try in `updates\follow.json`, and starts `VoraWorkerUpdate`; the same version is tried again only after 30 minutes, so a release whose install fails is not downloaded and run every minute by the service's recovery;
- the worker still exits 1, so if the install never happens the recovery brings the old worker back, refused and waiting for the next try. Setup waits for `VoraWorkerUpdate` to stop before it replaces `updater\Vora.Updater.exe`.

## Changes to the worker's code

Each one is a no-op unless the worker runs as a Windows service or on Windows. The Docker image's behaviour does not change.

| Where | Change |
|---|---|
| `Vora.Worker.csproj` | **Done (step 4):** `Microsoft.Extensions.Hosting.WindowsServices` (see *Effect on Docker*) |
| `WorkerProgram` / `WorkerHost` | **Done (step 4):** when `WindowsServiceHelpers.IsWindowsService()` (`WorkerService.IsRunningAsService`): the content root is the app folder, the host runs with `AddWindowsService()` (service name `VoraWorker`), the service stop cancels the connection through `ApplicationStopping`, and the exit code is passed back to the service control manager (`ServiceBase.ExitCode`); bad settings stop it with 0, see the service above. The console and Docker path keep `StopSignals` (SIGINT, SIGTERM) and their exit codes as they were. |
| `WorkerHost.Build` | **Done (step 4):** as a service, `C:\ProgramData\Vora Worker\worker.json` is read as a configuration file if it is there (keys as today: `Vora:ServerUrl`, `Vora:JoinToken`, …; environment variables still override it), logs go to `logs\vora-worker-yyyy-MM-dd.log` (dated in UTC, 14 days kept, `DailyFileLoggerProvider`), and warnings and errors also go to the Event Log under the source `VoraWorker`. Console logging stays for Docker. |
| `WorkerSettings.TempDirectoryFrom` | unchanged; the installer sets `Vora:TempDirectory` because a service's `Path.GetTempPath()` is a system folder |
| `LocalTranscodeExecutor`, `FfmpegCommand`, `HardwareProbe`, `SegmentProbe`, `SourceDuration` | **Done (step 3):** ffmpeg and ffprobe through one `ToolPaths` helper: the bare names on Linux (today's behaviour), `tools\ffmpeg.exe` beside the app on Windows. Not a `PATH` change: Windows searches System32 and the app folder before `PATH`, so a stray `ffmpeg.exe` could win. |
| `WorkerProgram` start | **Done (step 4):** on Windows, before connecting, it ends any ffmpeg or ffprobe still running from its own `tools\`, then puts itself in a job object with `KILL_ON_JOB_CLOSE` (`ChildProcessJob`, shared with the server), so every ffmpeg it starts dies with it (no change at the call sites; `LocalTranscodeRun.Stop` already kills the tree when the worker itself stops a job) |
| keep-awake | **Done (step 4):** not in `JobRunner` but the shared `KeepAwake` loop: every 30 s, a power request keeps the PC from sleeping on its idle timer while the job object has children, and is released when it has none (`SleepBlocker`; see the keep-awake row in [`windows-installer.md`](windows-installer.md)) |
| `WorkerRegistrationResult`, `SignalRServerLink`, `WorkerJoinTokenHandler`, `ServerConnection` | **Done (step 7a):** the `ServerVersion` field, the version headers checked at connect (409 + `X-Vora-Server-Version`), the worker logging both versions and exiting 1 |
| `Updates/ServerVersionFollower` | **Done (step 7d):** following the server's version, above; tested in `Vora.Worker.Tests/Updates` |
| `JobInputs.Map` | **Done (step 7a):** on Windows, a mapped path's separators become `\` |
| `WorkerCommandLine`, `Setup/` | **Done (step 7c):** the `check-server`, `write-settings` and `install-service` commands the installer runs (`ServerCheck`, `SettingsWriter`, `ServicePlan`, `ServiceAccounts`, `ServiceInstaller`), tested in `Vora.Worker.Tests/Setup` and `Vora.Api.Tests/Workers/ServerCheckTests` |

The GPU work (`GpuDeviceDiscovery`, `HostEnvironmentDetector`, `HardwareArguments`, `HardwareProbe`) is in [`windows-hardware.md`](windows-hardware.md) and lands once for both.

## Effect on Docker

- The worker and server images get the same files they get today, plus the `Microsoft.Extensions.Hosting.WindowsServices` assemblies (well under 1 MB) that Linux never loads. If even that is unwanted, the reference can be made conditional on a `win-*` runtime identifier; that costs a compile symbol and leaves the service code out of the Linux CI build, so the default is to include it.
- No change to the entrypoint, the environment variables, the exit codes or the logs of a Docker worker.
- The new `ServerVersion` field is optional on the wire: an old worker talking to a new server, and a new worker talking to an old server, both behave as today.
- A worker no longer logs each HTTP request it makes (four Information lines per segment upload, from `System.Net.Http.HttpClient`); those categories log warnings only (`WorkerHost.HttpClientLogCategory`), in Docker too.
- The connect header moves a version refusal earlier for Docker workers too. They see the same reason and exit 1 as now; a header missing (an older worker) falls through to the registration check, so nothing is refused that is accepted today.

## Testing

On clean VMs and on real GPUs: install, Check and Test pages with right and wrong values; NVIDIA, Intel and AMD each passing `self-test` **as a service** (session 0) under the built-in account and a named user; a job reading media over HTTP and over a mapped UNC share; stopping the service mid-job (the server takes the stream over, as `docker stop` does today); a killed `Vora.Worker.exe` leaving no ffmpeg behind; a server update pulling the worker along; a server restored to an older version pulling it back; sleep blocked while a job runs and allowed after; uninstall and reinstall keeping settings. Exit criterion per vendor, as for the server: Test hardware passes as a service and an SDR and an HDR film transcode on the worker with a seek and a failover.

Tested on the development PC (Windows 11, RTX 5080) on 2026-12-16 against a local server from the QA image: a silent install with `/SERVER=` joined as `NT SERVICE\VoraWorker` from session 0 with NVENC and 10-bit HEVC passing; the services, recovery, SID type, update service descriptor and folder ACLs as above; a silent re-run kept the account and restarted the worker; a silent install with no settings left the worker stopped; uninstall removed both services and the program files and kept `ProgramData`. Follow-the-server, the same day: a 1.3.9 worker installed against a 1.4.0 server (the QA image of #486) with `Vora:UpdateSource` on a local copy of a release whose manifest the real key signed was refused, fetched and checked the 1.4.0 installer, started `VoraWorkerUpdate`, which checked it again in `C:\Windows\SystemTemp\VoraWorkerUpdate` and ran it, and the 1.4.0 worker registered 22 s after the refusal; the old worker that recovery started meanwhile did not start a second update. Not yet tried: the pages by hand, a named user, a share, Intel or AMD, a clean VM.

## Open questions

- A *pause while I'm gaming* switch (a tray icon or a schedule) for a PC that is also someone's desktop; the server already moves a stream when a worker drops.
- Whether the Check button should also try a test upload, since a reverse proxy's body-size limit is the commonest failure ([`distributed-transcoding.md`](distributed-transcoding.md), reverse proxies).
