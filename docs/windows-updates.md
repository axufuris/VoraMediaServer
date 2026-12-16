# Windows self-update (planned)

**Status: being built.** The signed manifest and the update service are built (step 7b); nothing downloads or offers an update yet. Part of [`windows-installer.md`](windows-installer.md); reviewed against the code and redesigned on 2026-12-15 (the hand-off to the installer, the backup, the worker). A Windows server can find a new release, show it in Admin, and apply it with one click; automatic updating is an opt-in setting. A Windows [transcode worker](windows-worker.md) updates itself to its server's version. Docker has none of this: it keeps `docker pull`, and the feature is absent there, not just hidden.

## Decisions

| Question | Answer |
|---|---|
| Default | **Notify, then one click.** Automatic is an option an admin turns on. |
| Where it exists | Only an install made by our installer: `Vora:Install:Kind = WindowsInstaller` in the config file **and** `OperatingSystem.IsWindows()`. Anywhere else the endpoints return 404 and the web app never draws the card. |
| What authenticates an update | A **detached signature** over a small manifest, checked against a public key built into the server, the worker and the update service. Not Authenticode. |
| Who runs the installer | **`VoraUpdate`**, a separate on-demand service, after checking the signature itself. Never the server's own process. |
| Rollback | Not automatic. Migrations only go forward, so the safety net is a **database snapshot taken first**, plus the previous installer kept on disk. |
| Pre-releases | Never offered. |

## How it works (server)

1. **Check.** A worker (next to `ScheduledJobWorker`) asks the GitHub releases API for the latest release of the configured repository every 6 to 12 hours, with `If-None-Match`. The `latest` endpoint never returns drafts or pre-releases. The unauthenticated limit is 60 requests an hour per address, far above this. Offline or failing checks are silent and retried.
2. **Show.** `GET /api/system/update` (AdminOnly) returns the current version (`ServerVersion`), the newer one, its release notes link and whether it can be applied now. The admin sidebar's version label gets a dot; **System Settings** shows the card. `GET /api/system/version` stays as it is.
3. **Apply** (`POST /api/system/update/apply`, AdminOnly):
   1. Refuse unless the manifest is for the server, newer than the running version and allows updating from it (`minFrom`): no downgrades or replays.
   2. If streams, recordings or a running scan are active, say how many and ask to confirm. Automatic mode waits for an idle window instead (a setting; default 03:00 to 05:00 in the server's time zone, through `IServerCalendar`).
   3. Check free disk space for the download, the snapshot and the install, with room to spare.
   4. **Snapshot the database**: `pg_dump --format=custom` of Vora's database with the bundled `pg_dump.exe` into `updates\`, plus a normal Vora backup (`BackupManager.CreateBackupAsync`). The Vora backup alone is not enough: it holds configuration and user data by design and leaves out media rows and derived data ([`backups.md`](backups.md)), so it cannot undo a failed migration. With *Use my own PostgreSQL* the dump is skipped and the card says the admin's own database backups are the safety net. No snapshot, no update.
   5. Download the installer, manifest and signature to `updates\`, check the installer's size and SHA-256 against the signed manifest.
   6. Write `updates\request.json` (`UpdateRequest`: product and version only; the file names follow from them, `UpdateProducts`) and start the `VoraUpdate` service. Tell the admin pages *Updating…* over SignalR (a new `IClientNotifier` method to the admin group on `VoraHub`).
4. **After.** The new service writes `update-result.json` (version, time, success). Admin shows it on the next load, and how many Docker workers are now on the old version (Windows workers follow by themselves).

## The update service

A service cannot replace its own files while it runs, and the `Vora` account (a virtual account by default) has no right to run anything as an administrator. So each installer registers an update service of its own, **`VoraUpdate`** for the server and **`VoraWorkerUpdate`** for the worker (the same program from each product's `updater\` folder, so uninstalling one product never breaks the other): manual start, Local System, its service DACL allowing only its product's service account to start it. It is not running between updates.

When started it:
**Built (step 7b):** `src/Vora.Updater` (`Vora.Updater.exe --product server|worker --updates <folder> --service`), on the shared checks in `Vora.Transcoding/Updates`. Proved as a service under Local System on Windows 11: a signed request installed, a changed installer refused with exit code 1.

1. Reads `request.json` and deletes it, so a request is used once. The request must name the updater's own product.
2. Copies the manifest, signature and installer into a fresh folder under `C:\Windows\SystemTemp\VoraUpdate\` (`VoraWorkerUpdate\` for the worker; `<UTC stamp>-<version>`), and checks the **copy**: the signature against its own built-in key, the product, the version rules and the SHA-256 (`UpdateVerifier`). Only the first 64 KB of a manifest or signature are read, and an installer is never copied past the size the signed manifest gives. The folder is created with an ACL of SYSTEM and Administrators only (`SecureFolder`), inside Local System's own temp folder, because the service account can write `updates\` and could otherwise swap a file or plant a link between the check and the start. A request that fails any check is logged and dropped; the last three folders are kept.
3. Starts the installer from that folder with `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=<that folder>\install.log`, detached, and stops with exit code 0 (1 for a refusal, which the service control manager records). It runs outside the server's job object, so stopping the server cannot take the installer down. Its own log is `updater.log` beside those folders. Both logs sit with the copies, out of the service account's reach, for the same reason.
4. The installer stops `Vora`, then `VoraPostgres` (its binaries are replaced too and Windows will not replace a running file), replaces the program files including `updater\`, keeps `ProgramData\Vora`, and starts `VoraPostgres`, then `Vora`. Migrations run on start, as in Docker.

A file the service downloads has no mark of the web, so SmartScreen does not prompt. The unsigned installer is not an obstacle to updating.

## The worker

A worker must run exactly its server's version, so it does not check GitHub for "latest". When its server refuses it for its version (after accepting its join token), it fetches the **worker** manifest and installer of the server's version from the release tagged `v<version>`, writes `request.json` in `ProgramData\Vora Worker\updates\` and starts `VoraWorkerUpdate`, which checks and installs it the same way. A downgrade is allowed for the worker only, because a server restored to an older version needs matching workers; it is still only a release our key signed. Details in [`windows-worker.md`](windows-worker.md).

## The signature

- CI writes one manifest per product per release, `update-manifest-server.json` and `update-manifest-worker.json`: `{ product, version, file, size, sha256, notes, minFrom }`, and signs each with an **ECDSA P-256 / SHA-256** key. The private key is the secret `WINDOWS_UPDATE_SIGNING_KEY` (PKCS#8 PEM) of the repository's `windows-release` environment, which only `v*` tags can deploy from; Andy holds a copy offline. `openssl dgst -sha256 -sign` makes the signature (`<manifest>.sig`, DER); .NET verifies it with `ECDsa.VerifyData(..., DSASignatureFormat.Rfc3279DerSequence)`, which needs no extra package (`UpdateSignature`; a test checks a manifest `openssl dgst` signed). `installer/windows/sign-manifest.ps1` signs in the release workflow and then checks the signature against the public key in `UpdateSignature.cs`, so a secret holding another key fails the release instead of shipping updates nobody can install.
- The manifest is checked by `UpdateVerifier`: signature, then product, a plain `X.Y.Z` version (`ReleaseVersion`; no pre-releases), the installer named as its product's pattern (`Vora-Server-Setup-X.Y.Z.exe`, `Vora-Worker-Setup-X.Y.Z.exe`; Vora Desktop already ships as `Vora-Setup-X.Y.Z.exe`), then newer than the install and `minFrom` for the server, or exactly the version asked for the worker; size and SHA-256 of the installer last.
- Signing the manifest, not just the file, is what stops a replayed old release, a swapped file name or a worker installer fed to the server. `minFrom` lets a release say "update through 1.6 first" when a migration needs it.
- The public key is a constant (`UpdateSignature.VoraPublicKey` in `Vora.Transcoding`) the server, the worker and the update service share. A new key is introduced by a release the old key signed. If the private key is ever exposed, ship a release signed by the old key that carries the new one, and revoke the secret.
- Each side downloads from one fixed repository and asset-name pattern. No endpoint accepts a URL. A fork changes both the repository and the key; they are settings for that and for tests, in the config file only the installer and administrators can write.
- Why it matters: the update service runs the installer as Local System. A checksum from the same release catches a corrupt download but not a compromised release.

## Settings and API

- `ServerSetting`: `UpdateMode` (`Notify`, `Automatic`), `UpdateWindowStart`, `UpdateWindowEnd`; one migration. Harmless in Docker (unused columns with defaults).
- `GET /api/system/update`, `POST /api/system/update/apply`, `POST /api/system/update/check`; all AdminOnly and rate limited, 404 outside a Windows install. The OpenAPI spec gets them (see [`clients/openapi-codegen.md`](clients/openapi-codegen.md)); no native client uses them.
- Admin UI: a card in System Settings, an update dot on the version label. Follow [`frontend-admin.md`](frontend-admin.md): tokens, no Tailwind palette.

## Rollback by hand

Documented on the Install page, not automated: reinstall the previous installer from `updates\` (an older installer over a newer install is allowed with a confirmation), then restore the snapshot with the bundled `pg_restore --clean`. The snapshot and previous installer are kept until the next successful update.

## Tests

- Unit: manifest parse, signature good, bad and wrong key, wrong product, version ordering, `minFrom`, hash and size mismatch, idle-window maths, the 404 when the install kind is not `WindowsInstaller`, a request file changed after the check.
- On a VM: N-1 to N with data kept; update while a stream is running (refused, then confirmed); a corrupted download; a snapshot that fails (no update); the service failing to start after the update, then the rollback by hand; two checks in a row; no network; a Windows worker following its server up and back down.

## Open questions

- Keep the last two installers and snapshots in `updates\` or only one.
- A "skip this version" choice.
- Whether a failed start should offer the rollback in the installer's own UI.
- A matching *new version available* notice for Docker (a label only). Out of scope here.
