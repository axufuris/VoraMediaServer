# Windows self-update

**Status: built (step 9), with automatic mode.** A Windows server finds a new release, shows it in System Settings and installs it with one click; proved end to end on Windows 11 on 2026-12-16 (1.4.1 to 1.4.2 from a local release source, data kept, the dump, backup and logs where this page says). An admin can also let it install updates by itself in a nightly window when nothing is busy (*Automatic mode*, below), proved on the same PC the same day with a stream holding it off, then installing on the first idle tick. A Windows [transcode worker](windows-worker.md) updates itself to its server's version. Docker has none of this: it keeps `docker pull`, and the feature is absent there, not just hidden. Part of [`windows-installer.md`](windows-installer.md).

## Decisions

| Question | Answer |
|---|---|
| Default | **Notify, then one click.** An admin can turn on **Install updates automatically**, which installs in a window (03:00 to 05:00 in the server's time zone unless changed) when nothing is playing or recording. Off by default. |
| Where it exists | Only an install made by our installer: `Vora:Install:Kind = WindowsInstaller` and a full `Vora:Install:UpdatesFolder` in the config file **and** `OperatingSystem.IsWindows()` (`ServerInstall.CanUpdate`). Anywhere else the endpoints return 404 and the web app never draws the card. |
| What authenticates an update | A **detached signature** over a small manifest, checked against a public key built into the server, the worker and the update service. Not Authenticode. |
| Who runs the installer | **`VoraUpdate`**, a separate on-demand service, after checking the signature itself. Never the server's own process. |
| Rollback | Not automatic. Migrations only go forward, so the safety net is a **database snapshot taken first** and a Vora backup. |
| Pre-releases | Never offered. |

## How it works (server)

Code: `Vora.Application/Updates` (`ServerUpdateChecker`, `ServerUpdateRunner`, `ServerUpdateManager`, `ServerUpdateState`, `UpdateAttempt`, `ServerInstall`, `ServerActivity`, and for automatic mode `AutomaticServerUpdater`, `AutomaticUpdateWindow`, `AutomaticUpdateRecord`), the shared download and request code in `Vora.Transcoding/Updates/UpdateDownloads.cs`, `WindowsServerUpdateHost`, `ServerUpdateCheckWorker` and `AutomaticServerUpdateWorker` in `Vora.Infrastructure`, registered by `AddVoraServerUpdates`.

1. **Check.** `ServerUpdateCheckWorker` asks the GitHub latest-release API (`Vora:UpdateLatestRelease`) 2 minutes after start and then every 8 hours, with `If-None-Match` (a 304 keeps the last answer). The `latest` endpoint never returns drafts or pre-releases, and a tag that is not a plain `vX.Y.Z` is ignored. When the release is newer, the checker fetches its signed server manifest and signature from `<Vora:UpdateSource>v<version>/` and verifies them (`UpdateVerifier`) before offering anything. Problems are kept as a sentence the card shows (GitHub answered 403, the installer is not published yet, the manifest was refused, GitHub could not be reached), never as an error page. The release page link is kept only when it is `https`.
2. **Show.** `GET /api/system/update` (AdminOnly) returns the running and available versions, the release page, when it last checked and any problem, whether the database is bundled, the stage of an update in progress or its failure, the last attempt and the update log folder (`ServerUpdateStatusVM`). `POST /api/system/update/check` checks now. The admin version label (`ServerVersionBadge`) gets an accent dot, and **System Settings** shows `ServerUpdateCard` below the Setup guide card. Changes reach admin pages as `ServerUpdateChanged` over SignalR.
3. **Apply** (`POST /api/system/update/apply { confirmBusy }`, AdminOnly; check and apply are rate limited to 10 a minute):
   1. Nothing found: `NoUpdate`. An update already running: `AlreadyUpdating`.
   2. Streams played in the last 2 minutes, open Live TV sessions, recordings in progress or running tasks: `Busy` with the four counts, and the card asks to confirm (`confirmBusy: true`). The counts come from `ServerActivity`, which automatic mode uses too.
   3. Otherwise `Started`, and the rest runs in the background, each step a stage the card shows:
   4. **Free space**: twice the installer, plus the database's size when it is bundled, plus 1 GB. Too little and nothing is changed.
   5. Earlier snapshots and installers in `updates\` are removed, except the running version's and the target's installers.
   6. **Snapshot**, bundled database only: `pg_dump --format=custom` with the bundled `pg_dump.exe` into `updates\vora-<running version>-<UTC stamp>.dump` (password through `PGPASSWORD`, never the command line). A Vora backup alone is not enough: it holds configuration and user data by design and leaves out media rows and derived data ([`backups.md`](backups.md)), so it cannot undo a failed migration. With *Use my own PostgreSQL* the dump is skipped and the card says the admin's own database backups are the safety net. A failed dump stops the update.
   7. **Backup**: a normal Vora backup with reason `update`.
   8. **Download** the installer into `updates\` (`.part`, then moved; its size and SHA-256 checked against the signed manifest), unless the right file is there already.
   9. Write `updates\request.json` (`UpdateRequest`: product and version only), the manifest and its signature, and `updates\attempt.json` (`{ from, to, at }`), then start `VoraUpdate`. The card says Vora restarts by itself in a few minutes.
4. **After.** The new version reads `attempt.json`: the attempt succeeded when the running version is its `to`. The card shows *Updated from 1.4.1* or, on a failed attempt, the folder with the update's logs. If the old server is still running 10 minutes after starting `VoraUpdate`, it reports that the update was not installed and points to the same folder.

## Automatic mode

Off by default. **Install updates automatically** on the update card turns it on, with the window it may install in: a start and an end time of day, 03:00 and 05:00 unless changed, read in the server's time zone (`ScheduleTimeZone` through `ScheduleClock`, like every other scheduled time). A window may cross midnight (23:00 to 01:00); one that starts and ends at the same time is refused.

- **Settings** are three `ServerSetting` columns, `AutomaticUpdatesEnabled` (false), `AutomaticUpdateWindowStart` (03:00) and `AutomaticUpdateWindowEnd` (05:00), so they are in the Server Settings backup section. They are saved with `PUT /api/system/update/automatic { enabled, windowStart, windowEnd }` (AdminOnly, `HH:mm`, 400 for a bad or empty window, 404 where updates do not exist) and come back on `GET /api/system/update` as `automatic`. The main settings form does not send them, so saving it never undoes the card.
- **When it installs.** `AutomaticServerUpdateWorker` calls `AutomaticServerUpdater.TickAsync` 3 minutes after start and then every 5 minutes. It starts an install when all of these hold:
  1. the switch is on and the server's clock is inside the window;
  2. the checker's last answer found a newer release (the 8-hourly check; nothing extra is asked of GitHub);
  3. no update is running (`ServerUpdateState`, the same guard as the button, so the two can never run at once);
  4. that version has not already failed here: an automatic attempt of it that did not reach it, or a hand-off to it that left this version running (`attempt.json`). The card's Update button still tries it, and a newer release is tried as usual;
  5. nothing is busy (`ServerActivity`): no stream played in the last 2 minutes, no open Live TV session (`ITimeshiftCoordinator.ActiveSessionCount`), no recording in progress, no running task, and no recording due to start before the window closes plus 30 minutes (`GetRecordingsStartingBeforeCountAsync`).
- **What it runs** is `ServerUpdateRunner.TryStart(update, automatic: true)`, the button's path: free space, the `pg_dump` snapshot, the backup, the download and its checks, `request.json` and `attempt.json`, then `VoraUpdate`. Busy, it checks again 5 minutes later until the window closes, then waits for the next day's window.
- **What it records**: `updates\automatic.json` (`AutomaticUpdateRecord`: version, when, and the failure if the runner reported one). The card shows the outcome under the switch: installed, installing, or failed with the reason. The file stays until the next automatic attempt replaces it.
- **Logs** (Information, one line each, no addresses or secrets): `The automatic update window (03:00 to 05:00) is open.`; `The automatic update to Vora 1.6.0 is waiting: 1 stream playing, 1 Live TV session.` (again only when the reason changes); `Installing Vora 1.6.0 automatically (running 1.5.0, window 03:00 to 05:00).`; `The automatic update window (03:00 to 05:00) closed without installing Vora 1.6.0: 1 stream playing. It tries again in the next window.`; `Vora 1.6.0 is not installed automatically: an earlier attempt to install it failed. Update on the System Settings page still tries it.` (once per version). The install itself logs its stages as the button's does.

## The update service

A service cannot replace its own files while it runs, and the `Vora` account (a virtual account by default) has no right to run anything as an administrator. So each installer registers an update service of its own, **`VoraUpdate`** for the server and **`VoraWorkerUpdate`** for the worker (the same program from each product's `updater\` folder, so uninstalling one product never breaks the other): manual start, Local System, its service DACL allowing only its product's service SID to start it (`ServerPlan.Updater`, `sc sdset`). It is not running between updates, and uninstalling removes it.

`src/Vora.Updater` (`Vora.Updater.exe --product server|worker --updates <folder> --service`), on the shared checks in `Vora.Transcoding/Updates`. When started it:

1. Reads `request.json` and deletes it, so a request is used once. The request must name the updater's own product.
2. Copies the manifest, signature and installer into a fresh folder under `C:\Windows\SystemTemp\VoraUpdate\` (`VoraWorkerUpdate\` for the worker; `<UTC stamp>-<version>`), and checks the **copy**: the signature against its own built-in key, the product, the version rules and the SHA-256 (`UpdateVerifier`). Only the first 64 KB of a manifest or signature are read, and an installer is never copied past the size the signed manifest gives. The folder is created with an ACL of SYSTEM and Administrators only (`SecureFolder`), inside Local System's own temp folder, because the service account can write `updates\` and could otherwise swap a file or plant a link between the check and the start. A request that fails any check is logged and dropped. The last three folders are kept with their logs; only the newest keeps its installer.
3. Starts the installer from that folder with `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=<that folder>\install.log`, detached, and stops with exit code 0 (1 for a refusal, which the service control manager records). It runs outside the server's job object, so stopping the server cannot take the installer down. Its own log is `updater.log` beside those folders. Both logs sit with the copies, out of the service account's reach, for the same reason.
4. The installer's `PrepareToInstall` stops `Vora`, then `VoraPostgres` (its binaries are replaced too and Windows will not replace a running file), and waits up to 30 seconds for `VoraUpdate` to stop. It replaces the program files including `updater\`, keeps `ProgramData\Vora`, runs the setup helper again and starts `VoraPostgres`, then `Vora`. Migrations run on start, as in Docker.

A file the service downloads has no mark of the web, so SmartScreen does not prompt. The unsigned installer is not an obstacle to updating.

## The worker

A worker must run exactly its server's version, so it does not check GitHub for "latest". When its server refuses it for its version (after accepting its join token), it fetches the **worker** manifest and installer of the server's version from the release tagged `v<version>`, writes `request.json` in `ProgramData\Vora Worker\updates\` and starts `VoraWorkerUpdate`, which checks and installs it the same way. A downgrade is allowed for the worker only, because a server restored to an older version needs matching workers; it is still only a release our key signed. Details in [`windows-worker.md`](windows-worker.md).

## The signature

- CI writes one manifest per product per release, `update-manifest-server.json` and `update-manifest-worker.json`: `{ product, version, file, size, sha256, notes, minFrom }`, and signs each with an **ECDSA P-256 / SHA-256** key. The private key is the secret `WINDOWS_UPDATE_SIGNING_KEY` (PKCS#8 PEM) of the repository's `windows-release` environment, which only `v*` tags can deploy from; Andy holds a copy offline. `openssl dgst -sha256 -sign` makes the signature (`<manifest>.sig`, DER); .NET verifies it with `ECDsa.VerifyData(..., DSASignatureFormat.Rfc3279DerSequence)`, which needs no extra package (`UpdateSignature`; a test checks a manifest `openssl dgst` signed). `installer/windows/sign-manifest.ps1` signs in the release workflow and then checks the signature against the public key in `UpdateSignature.cs`, so a secret holding another key fails the release instead of shipping updates nobody can install.
- The manifest is checked by `UpdateVerifier`: signature, then product, a plain `X.Y.Z` version (`ReleaseVersion`; no pre-releases), the installer named as its product's pattern (`Vora-Server-Setup-X.Y.Z.exe`, `Vora-Worker-Setup-X.Y.Z.exe`; Vora Desktop already ships as `Vora-Setup-X.Y.Z.exe`), then newer than the install and `minFrom` for the server, or exactly the version asked for the worker; size and SHA-256 of the installer last.
- Signing the manifest, not just the file, is what stops a replayed old release, a swapped file name or a worker installer fed to the server. `minFrom` lets a release say "update through 1.6 first" when a migration needs it.
- The public key is a constant (`UpdateSignature.VoraPublicKey` in `Vora.Transcoding`) the server, the worker and the update service share. A new key is introduced by a release the old key signed. If the private key is ever exposed, ship a release signed by the old key that carries the new one, and revoke the secret.
- Each side downloads from one fixed repository and asset-name pattern. No endpoint accepts a URL. Why it matters: the update service runs the installer as Local System. A checksum from the same release catches a corrupt download but not a compromised release.

## Settings

Automatic mode's settings are in the database (*Automatic mode*, above). The rest are in the config file (`ProgramData\Vora\config\appsettings.json`), which only the installer and administrators can write; there is no admin page for them:

| Key | Default | Use |
|---|---|---|
| `Vora:Install:Kind`, `Vora:Install:UpdatesFolder`, `Vora:Install:Database` | written by the installer | whether updating exists, where `updates\` is, whether the database is bundled |
| `Vora:UpdateLatestRelease` | `https://api.github.com/repos/axufuris/VoraMediaServer/releases/latest` | the latest-release answer (`tag_name`, `html_url`, `draft`, `prerelease`) |
| `Vora:UpdateSource` | `https://github.com/axufuris/VoraMediaServer/releases/download/` | where `v<version>/<file>` is fetched from; the worker reads the same key |

`http` and `https` only. A fork changes both, and the signing key. To test an update, serve a signed manifest, its signature, the installer and a `latest` answer from a local folder and point both keys at it, then restart `Vora`. That is how the 2026-12-16 test ran.

## Rollback by hand

Not automated, but two steps, as an administrator:

1. `& "C:\Program Files\Vora\setup\Vora.ServerSetup.exe" restore-snapshot --no-start`, run from the version that failed, which is still the one in `Program Files`. It stops `Vora`, starts `VoraPostgres` if needed, and recreates the `vora` database from the newest `vora-*.dump` in `updates\` (`--file <path>` picks another) with the bundled `pg_restore --clean --create --if-exists --exit-on-error`, connected to `postgres` as the bundled database's owner with the password from the config file in `PGPASSWORD`. `--create` drops the whole database first, so tables the newer version added go too; a plain `--clean` would leave them for the next update's migrations to trip over. `--no-start` leaves `Vora` stopped, so the failed version never runs on the restored database (without it, `Vora` starts). With *Use my own PostgreSQL* there is no copy: restore your server from its own backups.
2. Run the previous release's installer (from its GitHub release page). Installing an older release over a newer one keeps the settings and data, and it starts `Vora`.

The older server then reads `attempt.json` and shows the attempt as failed, and automatic mode does not try that version again. `DatabaseSnapshots` and `ServerInstaller.RestoreSnapshot` in `Vora.ServerSetup`. The snapshot stays until the next update.

## Tests

- Unit: `UpdateVerifierTests` and `UpdateRunTests` (manifest, signature, products, versions, `minFrom`, hash and size, the request used once, refusals, kept folders), `ServerUpdateCheckerTests` and `ServerUpdateRunnerTests` (the GitHub answers, ETag, missing manifest, refused manifest, free space, snapshot and download failures, the files cleared, the attempt), `ServerConfigTests` and `ServerPlanTests` (the `UpdatesFolder` key, the `VoraUpdate` service and its DACL), `AutomaticServerUpdaterTests` (the window in and out, across midnight and in the server's time zone, each busy reason and the recording look-ahead, giving up for the day, a failed version not tried again, one install at a time, the card's settings and last attempt), `ServerUpdateEndpointTests` (the automatic settings saved, refused and absent), `ServerUpdateCard.test.tsx`.
- On Windows 11, 2026-12-16: 1.4.1 installed silently, the config pointed at a local release source, Check found 1.4.2, Update ran every stage, `VoraUpdate` verified and installed it, the server came back as 1.4.2 with its data and reported the attempt as succeeded; the uninstall left no service, folder or firewall rule.
- On the same PC, 2026-12-17, with installers built from this branch (1.4.3 to 1.4.6, Quick Sync chosen):
  - **Automatic, busy then idle:** a transcoding stream pinged for 8 minutes. The first tick logged *waiting: 1 stream playing*, and the first tick after the stream's 2 minutes ran out installed 1.4.4. The server was back in about 80 s with its data, `attempt.json` succeeded, and `automatic.json` said *Installed*.
  - **No network** (release source down): Check showed *Vora could not reach GitHub to check for an update.* and the server carried on.
  - **Failed snapshot:** with `pg_dump.exe` missing, and again with a `pg_dump.exe` that exits 2, the card said *Copying the database failed, so nothing was changed* with the reason, and nothing was changed.
  - **Corrupted download**, automatically: a signed 1.4.5 manifest over a changed installer was refused at the SHA-256 check after the snapshot and backup. Nothing was installed, and `automatic.json` recorded *Failed* with the reason.
  - **Failed start:** 1.4.6, built with a broken program `appsettings.json`, was installed automatically. `Vora` timed out starting (1053) and stayed stopped.
  - **Rollback:** the two steps above brought 1.4.4 back on the snapshot. A table added after the snapshot was gone, the library list was the snapshot's, `vector` was in place and `vora` still owned the database. The card showed the 1.4.6 attempt as failed, and the next automatic tick logged that 1.4.6 is not tried again.
- Still to run on a VM: the same on a clean machine, and an update confirmed through the card's busy dialog.

## Open questions

- A "skip this version" choice.
- A matching *new version available* notice for Docker (a label only). Out of scope here.
