# Distributed transcoding (being built)

**Status: approved 2026-12-02, built in four steps; steps 1 to 3 are done, step 4 is not built yet; nothing ships switched on.** With no workers configured, the server behaves exactly as before. Each step's state is noted below. A worker can test a machine (*Try the self-test*) and connect to a server, register and send heartbeats (*Try a worker against a server*), but the server sends it no transcodes yet.

The server can hand playback transcodes to **workers**: other machines with a GPU (mini PCs in a Kubernetes cluster, or any PC running Docker), so two streams that need transcoding can run on two machines. Docker first: nothing in the server is Kubernetes-specific.

```
clients ──HLS──▶ Vora server ◀── outbound connection ── worker (node A, iGPU)
                     │ jobs ─────────────────────────▶ worker (node B, iGPU)
                     ◀────── finished segments ───────┘
```

## Principles

- **Off by default.** No setting, no worker, no change. A transcode with no worker free runs on the server as today.
- **The server decides, workers only run ffmpeg.** What to play and how (`PlaybackDecisionVM`, the segment plan, the bitrate) stays on the server. A worker resolves its own GPU and builds the ffmpeg arguments with the same code the server uses.
- **Workers dial out.** No inbound port on a worker and no database access. Clients never talk to workers.
- **One repo, one version.** A worker refuses a server of another version, with a log line naming both.
- **No admin UI in this round.** The server and workers are configured through environment variables (or appsettings); status is an admin API endpoint and the logs. A Workers page comes later.

## Projects and images

| Project | What |
| --- | --- |
| `Vora.Transcoding` (new) | the transcoding core: ffmpeg argument building, GPU discovery and probes, the single-run executor (start, progress from stderr, pause/resume keys, kill, exit report), segment publishing (`.part` to `.ts` from the segment list), process helpers, and the worker protocol both sides share (`Workers/`: `WorkerProtocol`, `WorkerRegistration`, `WorkerRegistrationResult`, `WorkerHeartbeat`, `WorkerGpu`, `WorkerAccelerator`). References `Vora.Domain` only. |
| `Vora.Worker` (new) | console host (`Microsoft.Extensions.Hosting`: settings from environment variables and `--Key=Value`, console logs): `self-test`, and `run` (`Connection/`: connects, registers, heartbeats; runs jobs and uploads segments in step 4). References `Vora.Transcoding` only. |
| `Vora.Infrastructure` | keeps the server side: sessions, seeks, slots, placement, settings, the database. |

- **Why `Vora.Transcoding` references `Vora.Domain`:** it needs the shared enums (`HardwareAccelerationType`, `VideoCodec`, `AudioCodec`, `StreamingState`). `Vora.Domain` brings `Pgvector` (and through it Npgsql), so the worker ships a few MB of database DLLs it never loads. The alternative, moving the enums below `Vora.Domain`, would break the rule that `Vora.Domain` depends on nothing. `Vora.Application` and `Vora.Infrastructure` reference `Vora.Transcoding`.
- **Moved types keep their namespaces** (`Vora.Infrastructure.Transcoding`, `Vora.Infrastructure.Settings`, `Vora.Application.Settings`, …), so call sites, tests and log categories (`docs/logs.md` level overrides) do not change. New types use `Vora.Transcoding`. Never leave the same full type name in two assemblies.
- **Images:** `ghcr.io/axufuris/vora-media-server` (unchanged) and `ghcr.io/axufuris/vora-transcode-worker`, built from a `worker` target in `src/Vora.Api/Dockerfile` that reuses the base stage (jellyfin-ffmpeg, GPU drivers, the `/usr/local/bin` symlinks). The worker stages sit **before** the server's final stage, so a build without `--target` still makes the server image, untouched. `worker-build` copies only `Directory.Build.props`, `Vora.Domain`, `Vora.Transcoding` and `Vora.Worker` into the SDK image and publishes Release, so it never needs the server's build stage or its Six Labors licence (a fork's PR has none). `worker-entrypoint.sh` sets up the user like `entrypoint.sh` (`PUID` / `PGID`, render-node groups, the warning for a node it can't open), owns the temp folder (`Vora__TempDirectory`, else `/tmp/vora-worker`) and runs `gosu vora dotnet Vora.Worker.dll "$@"`; the default command is `run`, so `self-test` has to be named.
- **CI:** the PR check's *Transcode worker* job builds the target, runs `self-test` on the runner's CPU (no GPU there) and `run` with no settings, which must exit 2 naming `Vora__ServerUrl` and `Vora__JoinToken`; a failure fails the check. `deploy-qa` pushes the worker on a merge to main (`qa`, `qa-<sha>`) and `deploy-prod` with the release tags (`X.Y.Z`, `X.Y`, `X`, `latest`), the same tags the server image gets, each in a job of its own so a worker failure never holds back the server image.

## Configuration (no UI yet)

Server (all off by default; `WorkersOptions`, the `Workers` section):

| Setting | Meaning |
| --- | --- |
| `Workers__Enabled` | `true` to accept workers. Off, nothing for workers is registered or mapped: `/hubs/workers` and `/api/admin/workers` are 404 like any unknown route. |
| `Workers__JoinToken` | shared secret a worker must present; required when enabled (enabled without it, the server logs one warning at startup and stays off); never logged. |
| `Workers__Dispatch` | `true` to send transcodes to workers (step 4). Read but unused so far; workers connect without it. |

Worker (all read by `run`; the command line takes them too, `--Vora:ServerUrl=…`):

| Setting | Meaning |
| --- | --- |
| `Vora__ServerUrl`, `Vora__JoinToken` | where to connect (`http://` or `https://`; a path base is kept, the hub is `<url>/hubs/workers`) and the shared secret. Required |
| `Vora__WorkerName` | shown in logs and status; defaults to the host name (a container's hostname, a pod's name) |
| `Vora__MaxGpuTranscodes`, `Vora__MaxCpuTranscodes` | slots it offers, default 2 and 0, whole numbers of 0 or more; CPU 0 means GPU work only |
| `Vora__PathMappings` | server path `=>` worker path, one per line, same format as the webhook path mappings; sent with the registration and listed, used in step 4 |
| `Vora__TempDirectory` | where ffmpeg writes before segments are uploaded (step 4), and the self-test's folder; default `<system temp>/vora-worker` (`/tmp/vora-worker` in the image) |

A missing or unreadable setting makes `run` print each problem, what to set and that `self-test` needs neither, and exit 2. A revocable, admin-issued token per worker replaces the shared secret when the admin UI arrives.

## Try the self-test

`self-test` checks a machine before it joins. It prints the worker's version, the first line of `ffmpeg -version`, what `HostEnvironmentDetector` sees (jellyfin-ffmpeg, WSL2, the NVIDIA Vulkan ICD), the GPUs `GpuDeviceDiscovery` finds, and the server's Auto detection through `HardwareResolver`: each candidate's 2-second H.264 test, then its 10-bit HEVC test and, for AMD, the Vulkan tone-map test, with the time and FFmpeg's reason for a failure, and which one Auto picks. It then makes a 10-second 1920x1080 30 fps H.264 + AAC Matroska clip (`testsrc2` and a `sine` tone) and transcodes it through `LocalTranscodeExecutor` the way the server does for a player that needs 1280x720 H.264 and AAC under a 4 Mbps cap (the same `PlaybackDecisionVM` fields, an even 4-second `SegmentPlan`, `PlaybackArguments.Build`), once on the CPU and once on each GPU that passed. Each run reports the segments written, FFmpeg's fps and speed, the time, the first segment as ffprobe reads it, and FFmpeg's last lines when it fails. Everything goes into a `self-test-*` folder under the temp folder, deleted afterwards.

```sh
docker run --rm ghcr.io/axufuris/vora-transcode-worker self-test
docker run --rm --device /dev/dri ghcr.io/axufuris/vora-transcode-worker self-test
docker run --rm --gpus all ghcr.io/axufuris/vora-transcode-worker self-test
docker run --rm ghcr.io/axufuris/vora-transcode-worker self-test --json
```

The first uses the CPU only, the second an Intel or AMD GPU, the third NVIDIA (the Container Toolkit, or Docker Desktop on WSL2). `:latest` arrives with the next release; `:qa` is main. To build it yourself: `docker build --target worker -t vora-transcode-worker -f src/Vora.Api/Dockerfile .`

- **Exit code:** 0 when at least the CPU transcode works (a GPU that fails is reported, not fatal), 1 when it doesn't, 2 for an unknown command. `--version` prints the version.
- **Output:** the report on stdout (`--json` for a script); logs on stderr, warnings and up (`Logging__LogLevel__Default=Information` adds the `Hardware test:` lines).

## Try a worker against a server

On the server (its compose `environment:` or `-e` on its `docker run`), then restart it:

```sh
Workers__Enabled=true
Workers__JoinToken=<a long random string, e.g. from openssl rand -hex 32>
```

It logs `Transcode workers can connect at /hubs/workers with the join token.` Then on any PC with Docker, with the image of the server's version:

```sh
docker run -d --name vora-worker --restart unless-stopped --device /dev/dri \
  -e Vora__ServerUrl=http://192.168.1.10:8080 -e Vora__JoinToken=<the same string> \
  -e Vora__WorkerName=node-a ghcr.io/axufuris/vora-transcode-worker:qa
docker logs -f vora-worker
```

`run` logs at Information (on stderr): it tests the GPUs as `self-test` does (no test transcodes) and logs what passed and its slots, then `Connecting to … (attempt 1)` and `Registered with … as worker <id>`. The server logs `Transcode worker node-a (version 1.4.0) joined: VAAPI on /dev/dri/renderD128 (10-bit HEVC); 2 GPU and 0 CPU transcode slots.`, and an admin's profile token lists it: `curl -H "Authorization: Bearer <token>" http://192.168.1.10:8080/api/admin/workers`. `docker stop vora-worker` disconnects it cleanly (`… left: it disconnected.`); a worker that vanishes is dropped within about 16 s (`… left: no heartbeat for 15 s, so the server closed its connection.`).

- **Exit codes of `run`:** 0 when SIGTERM or SIGINT stopped it, 1 when the server refused it (another version or protocol, or a wrong join token), 2 when a setting is missing or unreadable. A refusal is never retried. Anything else (server down or restarting, 404 because workers are off there, 429, a lost connection) is retried after 1, 2, 4, 8 and 16 s, then every 30 s, each attempt logged; after a lost connection it registers again under a new id.

## Protocol

- **Transport:** a SignalR hub at `/hubs/workers` (`WorkerHub`), mapped only when workers are on, JSON with enums as strings. The worker connects out (WebSockets, else what the server offers).
- **Sign-in:** the join token is the worker's bearer token (`Authorization: Bearer …`, or the `access_token` query parameter SignalR clients use on a WebSocket). Its own authentication scheme checks it (`WorkerJoinTokenHandler`, scheme `TranscodeWorker`), used only by the hub's policy; the users' JWT scheme stays the default and is unchanged. A user token can't open the worker hub, and the join token signs in nowhere else. Both tokens are hashed (SHA-256 of the UTF-8 bytes) and compared with `CryptographicOperations.FixedTimeEquals`, so neither the content nor the length leaks through timing. A missing or wrong token is a 401 and a warning naming the client address, never the token; 10 of them from one address within 5 minutes (`WorkerJoinAttempts`, a fixed window like `AuthStrict`) shut that address out with 429 until the window ends, the right token included.
- **Worker to server:** `Register(WorkerRegistration)` → `WorkerRegistrationResult` (built): name, version, `WorkerProtocol.Version`, GPUs (id, name, vendor), each accelerator that passed (type, device, vendor, `EncodesHdr`, Vulkan interop), slots, path mappings; refused unless the protocol and the version equal the server's (`ServerVersion.Read`), with a reason naming both. `Heartbeat(WorkerHeartbeat)` every 5 s (built): running jobs, 0 until step 4; a connection that beats without registering is closed. `Progress` (job, fps, speed) and `JobExited` (job, launch, exit code, stderr tail, whether it was stopped) come in step 4.
- **Server to worker (step 4):** `StartJob` (job id, launch id, input, the decision fields the builder reads, `TranscodeOptions`, the segment launch, start segment, hardware preference), `Pause`, `Resume`, `Stop`.
- **Segments** come back over HTTP: `PUT /api/workers/jobs/{jobId}/segments/{name}` with a per-job token that only allows that job's prefix. The server writes them into its transcode folder under today's names, so playlists, serving, the HLS token rules and the janitors are unchanged.
- **Input:** the worker reads the source from its own mount when the mapped path exists with the same size; otherwise from `GET /api/workers/jobs/{jobId}/source` (range requests, per-job token, expires with the job).

## Status on the server

- **`IWorkerRegistry`** (`Vora.Application/Workers/WorkerRegistry`, a singleton in memory, keyed by connection): id, connection id, name, version, GPUs, accelerators, slots, path mappings, connected at, last heartbeat, running jobs. A restart forgets every worker; they reconnect and register again.
- **`TranscodeWorkerWatchdog`** (`Vora.Infrastructure/Workers`, registered only when on) checks every second and drops a worker 15 s after its last heartbeat (`WorkerProtocol.HeartbeatTimeout`, three missed 5-second beats), logs it and closes its connection.
- **`GET /api/admin/workers`** (`AdminOnly`, mapped only when on) answers the list as `WorkerVM`s (no token, no connection id), by name.
- **Logs** (`Vora.Application.Workers.WorkerRegistry`): one Information line when a worker joins (name, version, accelerators, slots) and one when it leaves (disconnected, connection lost, or no heartbeat), a Warning for a refused registration.

## Placement and failure

- `ITranscodeExecutor` (built in step 1): `Prepare(job)` gives a run with its FFmpeg arguments, `Start(callbacks)` starts it, and the run reports progress and one exit, pauses, resumes and stops. The job carries what the builder needs (input, output paths, decision, `TranscodeOptions`, segment launch, the hardware the server chose), so a worker can resolve its own GPU and build its own arguments. `LocalTranscodeExecutor` is today's process code, unchanged; `WorkerTranscodeExecutor` comes in step 4.
- **Placement** (only with `Workers__Dispatch`): a worker with a free slot that can do what the decision needs (10-bit HEVC to keep HDR), least loaded first; a session stays on its worker across seeks; otherwise the server itself.
- **Slots:** each worker's slots come from its registration; its encodes are their own `IEncodeSource`, so `EncodeSlots` counts them apart from the server's `MaxGpuTranscodes` / `MaxCpuTranscodes`.
- **Failure:** three missed heartbeats (15 s) mark a worker gone (built); its jobs restart from the first segment not yet on the server, on another worker or locally, the way `RetryOnCpuAsync` restarts a failed GPU encode. A GPU failure on a worker retries on the CPU, as on the server.
- **Drain:** SIGTERM makes a worker stop taking jobs and hand its running ones back, so a Kubernetes rollout or a PC shutting down costs a pause, not an error. Today SIGTERM disconnects cleanly.

## Not in this round

Live TV and timeshift (the server feeds ffmpeg through live pipes), DVR conversion, thumbnails, marker analysis, the music transcode cache and subtitle extraction run on the server as before. Batch jobs are the natural next step; live TV last.

## Steps

| Step | Done when |
| --- | --- |
| 1. Extract `Vora.Transcoding` | the server uses it with no change in behaviour: every transcoding and hardware test passes with at most a changed `using`, and the server image builds. **Done**, as two PRs: the code moves (#386), then the `ITranscodeExecutor` seam with `LocalTranscodeExecutor` |
| 2. `Vora.Worker` + image + CI | `docker run --device /dev/dri ghcr.io/axufuris/vora-transcode-worker self-test` lists the GPUs, runs the probes and a test transcode, prints a report; no server change. **Done**: `Vora.Worker` with `self-test`, the `worker` target, the PR check that runs it on the CPU, and the QA and production pushes |
| 3. Workers connect | with `Workers__Enabled` and a token, a worker registers, heartbeats and shows in `GET /api/admin/workers` and the logs; a disconnect is noticed; with it off nothing is listening. **Done**: the hub, its sign-in, the registry, the watchdog, the list, `run`; proven in process (`tests/Vora.Api.Tests/Workers/`, which runs the worker's own `ServerConnection` against the server through the `worker` extern alias, since both apps have a `Program`) and with the worker image over a real port against a test host running the server's pipeline on an in-memory database (good token, wrong token, another version, disconnect, reconnect backoff). Against the QA server with an RTX 5080 worker: pending |
| 4. Jobs on workers | with `Workers__Dispatch`, a transcode runs on a worker, seeks work, killing the worker moves the stream, none free means local; off means nothing changes. Proven with two Docker hosts. |

Each step is its own PR on main, merged before the next starts.

## Security

The join token gives a worker media paths and the right to upload segments: treat it like a password (a long random string; Kubernetes: a Secret). It is compared in constant time, never logged, and wrong guesses are limited per address (*Protocol*). Job tokens are scoped to one job and expire with it. Workers hold no database credentials. Use TLS (the usual reverse proxy) when workers connect over a network you do not trust.

## Kubernetes, briefly

One worker pod per GPU node: a DaemonSet with a `nodeSelector` for the GPU nodes, `/dev/dri` from the Intel or AMD device plugin (or `nvidia.com/gpu`), `Vora__ServerUrl` and `Vora__JoinToken` from a Secret, the media mounted read-only at the same path as the server (or a path mapping), and a `preStop` hook that drains. Any PC with Docker runs the same image with `docker run`.
