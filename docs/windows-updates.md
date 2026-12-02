# Windows self-update (planned)

**Status: planned, not built.** Part of [`windows-installer.md`](windows-installer.md). A Windows install can find a new release, show it in Admin, and apply it with one click. Automatic updating is an opt-in setting. Docker has none of this: it keeps `docker pull`, and the feature is absent there, not just hidden.

## Decisions

| Question | Answer |
|---|---|
| Default | **Notify, then one click.** Automatic is an option an admin turns on. |
| Where it exists | Only a Windows install made by our installer. The installer writes `Vora:Install:Kind = WindowsInstaller` into the config file; the check also needs `OperatingSystem.IsWindows()`. Anywhere else the endpoints return 404 and the web app never draws the card. |
| What authenticates an update | A **detached signature** over a small manifest, checked against a public key built into the server. Not Authenticode. |
| Rollback | Not automatic. Migrations only go forward, so the safety net is the **backup taken first**, plus the previous installer kept on disk. |
| Pre-releases | Never offered. |

## How it works

1. **Check.** A worker (next to `ScheduledJobWorker`) asks the GitHub releases API for the latest release of the configured repository every 6 to 12 hours, with `If-None-Match`. The unauthenticated limit is 60 requests an hour per address, so this is far below it. Offline or failing checks are silent and retried.
2. **Show.** `GET /api/system/update` (AdminOnly) returns the current version, the newer one, its release notes link and whether it can be applied now. The admin sidebar's version label gets a dot; **System Settings** shows the card. `GET /api/system/version` stays as it is.
3. **Apply** (`POST /api/system/update/apply`, AdminOnly):
   1. Refuse unless the manifest is newer than the running version (no downgrades or replays).
   2. If streams, recordings or a running scan are active, say how many and ask to confirm. Automatic mode waits for an idle window instead (a setting; default 03:00 to 05:00 in the server's time zone).
   3. Take a **backup** with `BackupManager` (all sections that are on by default). No backup, no update.
   4. Download the installer to `ProgramData\Vora\updates\`, check its size and SHA-256 against the signed manifest.
   5. Hand off to the installer (below), report *Updating…* to the page over SignalR, and stop.
4. **After.** The new service writes `update-result.json` (version, time, success). Admin shows it on the next load. If the service does not come back, the installer's log and the pre-update backup are what to use (see Rollback).

## The signature

- CI creates `update-manifest.json`: `{ version, file, size, sha256, notes, minFrom }`, and signs it with an **ECDSA P-256 / SHA-256** key held as a protected-environment secret of the release workflow. `openssl dgst -sha256 -sign` makes the signature; the server verifies it with `ECDsa.VerifyData(..., DSASignatureFormat.Rfc3279DerSequence)`, which needs no extra package.
- Signing the manifest, not just the file, is what stops a replayed old release or a swapped file name. `minFrom` lets a release say "update through 1.6 first" when a migration needs it.
- The public key is a constant in the server. A new key is introduced by a release the old key signed. If the private key is ever exposed, ship a release signed by the old key that carries the new one, and revoke the secret.
- The server downloads from one fixed repository and asset-name pattern. No endpoint accepts a URL. A fork changes both the repository and the key; they are in `appsettings` for that and for tests.
- Why it matters: the installer runs as the service account, which is SYSTEM by default. A checksum from the same release catches a corrupt download but not a compromised release.

## Handing off to the installer

A service cannot replace its own files while it runs. The server starts a **one-shot scheduled task as SYSTEM** (`schtasks /create /sc once`, run now, deleted after) that runs the installer with `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=<updates\install.log>`. The installer stops `Vora` (and leaves `VoraPostgres` running until the files are swapped, then restarts both in order), replaces the program files, keeps `ProgramData\Vora`, and starts the services. Migrations run on start, as for Docker.

A scheduled task, not a child process, because the ffmpeg job object and the service stop would otherwise take an updater child down with them.

A file the service downloads has no "downloaded from the internet" mark, so SmartScreen does not prompt. The unsigned installer is not an obstacle to updating.

## Settings and API

- `ServerSetting`: `UpdateMode` (`Notify`, `Automatic`), `UpdateWindowStart`, `UpdateWindowEnd`; one migration.
- `GET /api/system/update`, `POST /api/system/update/apply`, `POST /api/system/update/check`; all AdminOnly and rate limited. The OpenAPI spec gets them (see [`clients/openapi-codegen.md`](clients/openapi-codegen.md)); no native client uses them.
- Admin UI: a card in System Settings, an update dot on the version label. Follow `docs/frontend-admin.md`: tokens, no Tailwind palette.

## Tests

- Unit: manifest parse, signature good, bad and wrong key, version ordering, `minFrom`, hash mismatch, size mismatch, idle-window maths, the 404 when the install kind is not `WindowsInstaller`.
- On a VM: N-1 to N with data kept; update while a stream is running (refused, then confirmed); a corrupted download; a backup that fails; the service failing to start after the update; two checks in a row; no network.

## Open questions

- Keep the last two installers in `updates\` or only one.
- A "skip this version" choice.
- Whether a failed start should offer **Restore the pre-update backup** in the installer's own UI.
- A matching *new version available* notice for Docker (a label only). Out of scope here.
