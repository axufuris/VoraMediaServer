# Distributed transcoding

**Status: approved 2026-12-02, built in four steps, all four built; nothing ships switched on.** With no workers configured, or `Workers__Dispatch` off, the server behaves exactly as before. A worker can test a machine (*Try the self-test*), connect to a server and register (*Try a worker against a server*), and, with dispatch on, run the server's playback transcodes (*Try dispatch*). **The user-facing setup** (what to put in the server's and each worker's variables, `docker run`, compose, Unraid fields, media access, reverse proxies) is in the README under *Optional: transcode workers*, and the Unraid worker template is `unraid/vora-transcode-worker.xml`; keep all three in step when a setting changes. The worker image's first release is 1.5.0.

The server can hand playback transcodes to **workers**: other machines with a GPU (mini PCs in a Kubernetes cluster, or any PC running Docker), so two streams that need transcoding can run on two machines. Docker first: nothing in the server is Kubernetes-specific. A native Windows worker (a service with its own installer, no Docker Desktop) is planned in [`windows-worker.md`](windows-worker.md).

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
| `Vora.Transcoding` | the transcoding core: ffmpeg argument building, GPU discovery and probes, the single-run executor (start, progress from stderr, pause/resume keys, kill, exit report), segment publishing (`.part` to `.ts` from the segment list), process helpers, and the worker protocol both sides share (`Workers/`: `WorkerProtocol`, the registration and heartbeat records, `WorkerJobMessages`). References `Vora.Domain` only. |
| `Vora.Worker` | console host (`Microsoft.Extensions.Hosting`: settings from environment variables and `--Key=Value`, console logs): `self-test`, and `run` (`Connection/`: connects, registers, heartbeats; `Jobs/`: `JobRunner` runs jobs and uploads segments). References `Vora.Transcoding` only. |
| `Vora.Infrastructure` | keeps the server side: sessions, seeks, slots, placement (`Workers/TranscodeWorkerDispatch`, `WorkerTranscodeExecutor`), settings, the database. |

- **Why `Vora.Transcoding` references `Vora.Domain`:** it needs the shared enums (`HardwareAccelerationType`, `VideoCodec`, `AudioCodec`, `StreamingState`). `Vora.Domain` brings `Pgvector` (and through it Npgsql), so the worker ships a few MB of database DLLs it never loads. The alternative, moving the enums below `Vora.Domain`, would break the rule that `Vora.Domain` depends on nothing.
- **Moved types keep their namespaces** (`Vora.Infrastructure.Transcoding`, `Vora.Application.Settings`, …), so call sites, tests and log categories (`docs/logs.md` level overrides) do not change. New types use `Vora.Transcoding`. Never leave the same full type name in two assemblies.
- **Images:** `ghcr.io/axufuris/vora-media-server` (unchanged) and `ghcr.io/axufuris/vora-transcode-worker`, built from a `worker` target in `src/Vora.Api/Dockerfile` that reuses the base stage (jellyfin-ffmpeg, GPU drivers). The worker stages sit **before** the server's final stage, so a build without `--target` still makes the server image. `worker-build` copies only `Directory.Build.props`, `Vora.Domain`, `Vora.Transcoding` and `Vora.Worker` and publishes Release, so it never needs the server's build stage or its Six Labors licence. `worker-entrypoint.sh` sets up the user like `entrypoint.sh` (`PUID` / `PGID`, render-node groups), owns the temp folder and runs `gosu vora dotnet Vora.Worker.dll "$@"`; the default command is `run`.
- **CI:** the PR check's *Transcode worker* job builds the target, runs `self-test` on the CPU and `run` with no settings (must exit 2 naming `Vora__ServerUrl` and `Vora__JoinToken`). `deploy-qa` and `deploy-prod` push the worker with the server's tags, each in a job of its own.

## Configuration (no UI yet)

Server (all off by default; `WorkersOptions`, the `Workers` section):

| Setting | Meaning |
| --- | --- |
| `Workers__Enabled` | `true` to accept workers. Off, nothing for workers is registered or mapped: `/hubs/workers`, `/api/admin/workers` and `/api/workers/jobs/…` are 404 like any unknown route. |
| `Workers__JoinToken` | shared secret a worker must present; required when enabled (enabled without it, the server logs one warning at startup and stays off); never logged. |
| `Workers__Dispatch` | `true` to send playback transcodes, and listening for read-along, to workers. Needs the two above. Off, workers can connect and are listed, but every transcode runs on the server and the job routes are not mapped. |

Worker (all read by `run`; the command line takes them too, `--Vora:ServerUrl=…`):

| Setting | Meaning |
| --- | --- |
| `Vora__ServerUrl`, `Vora__JoinToken` | where to connect (`http://` or `https://`; a path base is kept, the hub is `<url>/hubs/workers`) and the shared secret. Required |
| `Vora__WorkerName` | shown in logs and status; defaults to the host name |
| `Vora__MaxGpuTranscodes`, `Vora__MaxCpuTranscodes` | slots it offers, default 2 and 0, whole numbers of 0 or more; 0 offers none of that kind |
| `Vora__ListenToBooks` | `false` to never listen to audiobooks; default `true`, when whisper.cpp runs on the worker |
| `Vora__PathMappings` | server path `=>` worker path, one per line, same format as the webhook path mappings; the longest prefix that ends at a folder boundary wins |
| `Vora__TempDirectory` | where ffmpeg writes before segments are uploaded (`jobs/<job id>/`, deleted when the job ends), and the self-test's folder; default `<system temp>/vora-worker` (`/tmp/vora-worker` in the image) |

A missing or unreadable setting makes `run` print each problem, what to set and that `self-test` needs neither, and exit 2.

## Try the self-test

`self-test` checks a machine before it joins: the worker's version, `ffmpeg -version`, what `HostEnvironmentDetector` sees, the GPUs `GpuDeviceDiscovery` finds, each candidate's 2-second H.264, 10-bit HEVC and (AMD) Vulkan tone-map tests through `HardwareResolver`, and which one Auto picks. It then transcodes a 10-second 1080p clip through `LocalTranscodeExecutor` the way the server does for a 720p H.264 player under 4 Mbps, on the CPU and on each GPU that passed, and reports segments, fps, speed and the first segment as ffprobe reads it.

```sh
docker run --rm ghcr.io/axufuris/vora-transcode-worker self-test
docker run --rm --device /dev/dri ghcr.io/axufuris/vora-transcode-worker self-test
docker run --rm --gpus all ghcr.io/axufuris/vora-transcode-worker self-test --json
```

Exit 0 when at least the CPU transcode works, 1 when it doesn't, 2 for an unknown command. The report goes to stdout, logs to stderr.

## Try a worker against a server

On the server set `Workers__Enabled=true` and `Workers__JoinToken=<a long random string, e.g. openssl rand -hex 32>`, and restart; it logs `Transcode workers can connect at /hubs/workers with the join token.` On any PC with Docker, with the image of the server's version:

```sh
docker run -d --name vora-worker --restart unless-stopped --device /dev/dri \
  -e Vora__ServerUrl=http://192.168.1.10:8080 -e Vora__JoinToken=<the same string> \
  -e Vora__WorkerName=node-a -v /srv/media:/media:ro ghcr.io/axufuris/vora-transcode-worker:qa
```

`run` tests the GPUs as `self-test` does (no test transcodes), logs what passed and its slots, then `Registered with … as worker <id>`. The server logs `Transcode worker node-a (version 1.4.0) joined: …; 2 GPU and 0 CPU transcode slots.`, and `GET /api/admin/workers` (an admin's token) lists it. `docker stop` disconnects it cleanly; a worker that vanishes is dropped within about 16 s. **Exit codes of `run`:** 0 when SIGTERM or SIGINT stopped it, 1 when the server refused it (another version or protocol, a wrong join token), 2 for a bad setting. Anything else is retried after 1, 2, 4, 8 and 16 s, then every 30 s; after a lost connection it registers again under a new id.

## Try dispatch

Add `Workers__Dispatch=true` on the server and restart; it logs `Playback transcodes go to a transcode worker with a free slot, else run on this server (Workers__Dispatch).` Play something that needs a transcode. The server logs `The transcode of <id> goes to transcode worker node-a on a GPU slot.`, `Sent the transcode of <id> from segment 0 to transcode worker node-a.` and then `FFmpeg transcode launched for <id> startSegment=0 on transcode worker node-a with NVIDIA (NVENC) on 0 (10-bit HEVC): ffmpeg …`, the worker's own command. The worker logs `Job 12 for <id> from segment 0 on …, reading /media/… on this worker` (or `the server over HTTP (… is not on this worker)`) and `… ended: finished`. Playback info in the player shows the worker's encoder. `docker stop` on the worker mid-stream moves the stream (`The transcode of <id> moves from transcode worker node-a to … from segment N.`).

## Protocol

- **Transport:** a SignalR hub at `/hubs/workers` (`WorkerHub`), mapped only when workers are on, JSON with enums as strings. `WorkerProtocol.Version` is **3**; a worker of another protocol is refused at registration.
- **Sign-in:** the join token is the worker's bearer token (`Authorization: Bearer …`, or `access_token` on a WebSocket), checked by its own scheme (`WorkerJoinTokenHandler`, `TranscodeWorker`) used only by the hub's policy: SHA-256 of both, `FixedTimeEquals`, 401 and a warning naming the address (never the token), 10 wrong tokens from an address in 5 minutes give 429 until the window ends. A user token can't open the hub, and the join token signs in nowhere else.
- **Worker to server:** `Register(WorkerRegistration)` → `WorkerRegistrationResult`; `Heartbeat(WorkerHeartbeat)` every 5 s with its running jobs; `JobStarted` (job, the final argument list with the job token shown as `***`, the accelerator used, whether it encodes on it); `JobProgress` (job, fps, speed); `JobExited` (job, exit code, last 20 stderr lines, stopped, handed back). The server takes a job message only from the connection the job was sent to.
- **Server to worker:** `StartJob` (job id, the server's launch number, media item id, the `PlaybackDecisionVM`, `TranscodeOptions`, the `SegmentLaunch`, the segment and playlist file **names**, the source as `JobInput`: server path, size and the source URL, `JobHardware` (`GpuEncode`, `GpuDecode` or `Cpu`) and the job token); `PauseJob` / `ResumeJob` (client results: the worker answers whether ffmpeg took the key); `StopJob`.
- **Segments** come back over HTTP: `PUT /api/workers/jobs/{jobId}/segments/{name}` with the job token in `X-Vora-Job-Token` (`WorkerJobs.ReceiveSegmentAsync`). The name must be exactly `{media item id}_{n}.ts` with `n` written plainly, from the launch's start segment to the plan's end, and resolve inside the transcode folder (`SafePathResolver`). It is written to `{name minus .ts}.{job id}.ts.tmp` and renamed, under the job's lock, only while the job is live, so a segment is whole or absent, and an upload still arriving when its job ends never lands. Up to 1 GiB; 204, 400 for a bad name, 404 for an unknown job or token, 413, 503 when it could not be stored.
- **Input:** the worker maps the server path with `Vora__PathMappings` (unmapped, the same path) and reads it in place when it exists with the size the server sent; otherwise ffmpeg reads `GET /api/workers/jobs/{jobId}/source` with the job token as an input header (`-headers`). That route serves only the job's own source from the path the server holds, with range requests, never a path from the request.
- **Job tokens** are 32 random bytes per launch, kept as a SHA-256 hash, compared in constant time, and gone the moment the job ends (stopped, exited, or its worker left). They are never logged: the arguments the worker reports and every log line show `***`.

## Placement and failure

- `ITranscodeExecutor`: `Prepare(job)` gives a run, `Start(callbacks)` starts it, and the run reports progress, one exit, pauses, resumes and stops. `LocalTranscodeExecutor` is today's process code, unchanged. `WorkerTranscodeExecutor` sends `StartJob`; its run's arguments arrive with `JobStarted` (a `Started` callback), which is when `FFmpegTranscodeService` records the summary for Playback info and logs the launch line naming the worker.
- **Placement** happens in `StartTranscodeSessionAsync` before a local encode slot is taken, only with dispatch on (`TranscodeWorkerDispatch.Place`): video encoded with hardware encoding on (`UseHardwareAcceleration` and `UseHardwareEncoding`) needs a worker with a GPU that passed and a free GPU slot, and one whose GPU passed the 10-bit HEVC test when the decision keeps HDR; anything else (hardware encoding off, or copied video) needs a free CPU slot. The least loaded worker by share of that kind of slot wins, then fewest jobs, then name. No worker: the server runs it exactly as before, through `IEncodeSlots`. Kept local always: a source that is not an existing file, and a burned-in **external** subtitle (the worker would need the sidecar too).
- **Slots:** each worker's are counted per worker from the jobs the server has given it (`WorkerJobs.Loads`), never against the server's `MaxGpuTranscodes` / `MaxCpuTranscodes`; a worker's encode is left out of the server's `IEncodeSource`. The worker checks again and hands back a job it has no slot for; a new launch of the same media item replaces the old one there.
- **A session keeps its worker** across seeks and relaunches while that worker is connected: the seek stops the old job (`StopJob`, token gone) and starts the next on the same worker, from the segment asked for.
- **Upload before exit:** the worker uploads each finished `.ts` once, in order, deleting it after a success (an encode's `.ts` appears when ffmpeg renames its temp file; a copy's `.part` is published from ffmpeg's list first, as the server does), and sends `JobExited` only after the last upload. A segment the server will not take turns a clean exit into a hand-back, so the server never records the wrong end of the file. The server reads no other file ffmpeg writes on a worker.
- **Failure:** a worker that disconnects, or misses three heartbeats, hands back each of its jobs (`WorkerJobs.WorkerLeft`). A handed-back job restarts from the first segment not yet on the server, on another worker (never the one that handed it back) or on the server through its own slots (`MoveOffWorkerAsync`, the way `RetryOnCpuAsync` restarts), with waiting players kept waiting. A GPU failure on a worker retries on the CPU: that worker's, when it offers a CPU slot, else the server's; the session stays on the CPU. A CPU failure is not retried, as on the server.
- **Drain:** SIGTERM makes a worker refuse new jobs, kill its running ones, upload what they finished (within 20 s) and report them as handed back, then disconnect; the server moves them on. A lost connection kills the worker's jobs without a word: the server has already moved them.

## Listening to audiobooks

[Read-along](read-along.md) turns ten minutes of an audiobook at a time into words. `WhisperSpeechReader` makes the sound file, about 19 MB, and asks `WorkerListening` for a worker before it listens itself.

- **Who is asked:** a connected worker whose registration says `ListensToBooks`, with the fewest jobs running. One part at a time per worker. It takes no transcode slot, because whisper.cpp runs on half the processor at a low priority.
- **The job:** `StartListening` (job id, the model's name, size and SHA-256, the language, a token). The worker fetches `GET /api/workers/listening/{jobId}/model` when it doesn't have that model, then `…/sound`, runs whisper.cpp and sends its output to `PUT …/words`. `StopJob` ends it. The token works as it does for transcodes: these three addresses only, and only while the job runs.
- **The worker never downloads from the internet** and needs no path mappings. It keeps one model in `<temp>/models/` and checks it against the SHA-256.
- **Failure:** `ListeningFailed` gives the part back. The server then listens to that part itself, and passes that worker over for 15 minutes. A worker that leaves or shuts down gives its part back at once.

## Status on the server

- **`IWorkerRegistry`** (in memory, keyed by connection): id, name, version, GPUs, accelerators, slots, path mappings, connected at, last heartbeat, running jobs. **`WorkerJobs`** holds the jobs given out. A restart forgets both; workers reconnect.
- **`TranscodeWorkerWatchdog`** drops a worker 15 s after its last heartbeat, closes its connection and hands back its jobs.
- **`GET /api/admin/workers`** (`AdminOnly`) answers `WorkerVM`s (no token, no connection id), by name.
- **Logs:** a worker joining and leaving (`WorkerRegistry`); placement, launch, hand-back and moves (`FFmpegTranscodeService`).

## Not in this round

Live TV and timeshift (live pipes), DVR conversion, thumbnails, marker analysis, the music transcode cache and subtitle extraction run on the server. The decision still judges HDR by the server's own GPU, so a server without a 10-bit HEVC GPU never asks a worker to keep HDR. Batch jobs are the natural next step; live TV last.

## Steps

| Step | Done when |
| --- | --- |
| 1. Extract `Vora.Transcoding` | the server uses it with no change in behaviour. **Done** (#386 and the `ITranscodeExecutor` seam) |
| 2. `Vora.Worker` + image + CI | `self-test` lists the GPUs, runs the probes and a test transcode. **Done** |
| 3. Workers connect | a worker registers, heartbeats and shows in `GET /api/admin/workers`; a disconnect is noticed. **Done**, proven in process and with the worker image over a real port |
| 4. Jobs on workers | with `Workers__Dispatch`, a transcode runs on a worker, seeks stay on it, losing the worker moves the stream, none free means local; off means nothing changes. **Built**: proven in process with real jellyfin-ffmpeg (`tests/Vora.Api.Tests/Workers/TranscodeDispatchEndToEndTests`: the server plus the worker's own `JobRunner` and `ServerConnection`, segments served through the HLS route, a seek on the same worker, a dropped worker resumed on the server and a stopped worker handed to another with no gap, a remux cut at the file's keyframes, the source pulled over HTTP from a real port, dispatch off sending nothing; and, where a GPU passes the worker's own tests, a GPU slot encoding on it: run with an RTX 5080 through `docker run --gpus all -e NVIDIA_DRIVER_CAPABILITIES=all`). **Proven on QA** (2026-12-02): one worker on a Windows PC (Docker Desktop, RTX 5080 through WSL2) against the QA server behind its HTTPS proxy, pulling 4K Dolby Vision remuxes over HTTP. A start from the beginning, a resume and a jump half way through all played, each on one job (first segment in 7 s, 21 s for the jump to a part of the file nothing had read); the throttle paused and resumed the worker; a stopped worker handed its job back; and a worker killed mid-film (`docker kill`) was taken over by the server with no stall. The run found a player asking `/play` again restarting a slow first segment, fixed in #396 |

## Security

The join token gives a worker media paths and the right to start jobs: treat it like a password (a Kubernetes Secret). Job tokens are scoped to one launch, one media item's segment names and its one source file, and expire with it. Workers hold no database credentials. Use TLS (the usual reverse proxy) when workers connect over a network you do not trust: the source and segments cross it.

**Through a reverse proxy:** the hub needs WebSockets passed through, and each segment `PUT` is a body of several MB, which Nginx's default `client_max_body_size` (1 MB) refuses with 413 before the server sees it. The worker logs `The server refused segment … HTTP 413.` and keeps retrying while ffmpeg runs, and hands the job back only when ffmpeg ends, so the player stalls until then. On a LAN, point workers at the server's own address instead.

**Settings the server leaves alone:** placement reads `UseHardwareAcceleration` and `UseHardwareEncoding` (both on by default), not the server's own GPU, so a server with no GPU still sends video encodes to a worker's GPU slot. Turning hardware encoding off makes every encode a CPU job, which a worker takes only when it offers CPU slots (`Vora__MaxCpuTranscodes`, default 0).

## Kubernetes, briefly

One worker pod per GPU node: a DaemonSet with a `nodeSelector` for the GPU nodes, `/dev/dri` from the Intel or AMD device plugin (or `nvidia.com/gpu`), `Vora__ServerUrl` and `Vora__JoinToken` from a Secret, the media mounted read-only at the same path as the server (or a path mapping), and `terminationGracePeriodSeconds` of at least 30 so the drain finishes. Any PC with Docker runs the same image with `docker run`.
