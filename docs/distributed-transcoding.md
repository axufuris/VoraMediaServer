# Distributed transcoding (being built)

**Status: approved 2026-12-02, built in four steps; step 1 is done, steps 2 to 4 are not built yet; nothing ships switched on.** With no workers configured, the server behaves exactly as before. Each step's state is noted below.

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
| `Vora.Transcoding` (new) | the transcoding core: ffmpeg argument building, GPU discovery and probes, the single-run executor (start, progress from stderr, pause/resume keys, kill, exit report), segment publishing (`.part` to `.ts` from the segment list), process helpers. References `Vora.Domain` only. |
| `Vora.Worker` (new) | console host: connects, registers, runs jobs, uploads segments; `self-test` mode. References `Vora.Transcoding` only. |
| `Vora.Infrastructure` | keeps the server side: sessions, seeks, slots, placement, settings, the database. |

- **Why `Vora.Transcoding` references `Vora.Domain`:** it needs the shared enums (`HardwareAccelerationType`, `VideoCodec`, `AudioCodec`, `StreamingState`). `Vora.Domain` brings `Pgvector` (and through it Npgsql), so the worker ships a few MB of database DLLs it never loads. The alternative, moving the enums below `Vora.Domain`, would break the rule that `Vora.Domain` depends on nothing. `Vora.Application` and `Vora.Infrastructure` reference `Vora.Transcoding`.
- **Moved types keep their namespaces** (`Vora.Infrastructure.Transcoding`, `Vora.Infrastructure.Settings`, `Vora.Application.Settings`, …), so call sites, tests and log categories (`docs/logs.md` level overrides) do not change. New types use `Vora.Transcoding`. Never leave the same full type name in two assemblies.
- **Images:** `ghcr.io/axufuris/vora-media-server` (unchanged) and `ghcr.io/axufuris/vora-transcode-worker`, built from a `worker` target in `src/Vora.Api/Dockerfile` that reuses the base stage (jellyfin-ffmpeg, GPU drivers, the `/usr/local/bin` symlinks). PR checks build both; `deploy-qa` pushes both on a merge to main; `deploy-prod` pushes both with the release tags (`X.Y.Z`, `X.Y`, `X`, `latest`).

## Configuration (no UI yet)

Server (all off by default):

| Setting | Meaning |
| --- | --- |
| `Workers__Enabled` | `true` to accept workers. Off: the hub and the worker endpoints do not exist. |
| `Workers__JoinToken` | shared secret a worker must present; required when enabled; never logged. |
| `Workers__Dispatch` | `true` to send transcodes to workers (step 4). Workers can connect without it. |

Worker:

| Setting | Meaning |
| --- | --- |
| `Vora__ServerUrl`, `Vora__JoinToken` | where to connect and the shared secret |
| `Vora__WorkerName` | shown in logs and status; defaults to the host name |
| `Vora__MaxGpuTranscodes`, `Vora__MaxCpuTranscodes` | slots it offers; CPU 0 means GPU work only |
| `Vora__PathMappings` | server path `=>` worker path, one per line, same format as the webhook path mappings |
| `Vora__TempDirectory` | where ffmpeg writes before segments are uploaded |

A revocable, admin-issued token per worker replaces the shared secret when the admin UI arrives.

## Protocol

- **Transport:** a SignalR hub at `/hubs/workers` (the server already hosts SignalR). The worker connects out; the join token is its access token.
- **Worker to server:** `Register` (name, server version, protocol version, GPUs and what each passed in its probes: types, `EncodesHdr`, Vulkan; slots), `Heartbeat` (running jobs, load), `Progress` (job, fps, speed), `JobExited` (job, launch, exit code, stderr tail, whether it was stopped).
- **Server to worker:** `StartJob` (job id, launch id, input, the decision fields the builder reads, `TranscodeOptions`, the segment launch, start segment, hardware preference), `Pause`, `Resume`, `Stop`.
- **Segments** come back over HTTP: `PUT /api/workers/jobs/{jobId}/segments/{name}` with a per-job token that only allows that job's prefix. The server writes them into its transcode folder under today's names, so playlists, serving, the HLS token rules and the janitors are unchanged.
- **Input:** the worker reads the source from its own mount when the mapped path exists with the same size; otherwise from `GET /api/workers/jobs/{jobId}/source` (range requests, per-job token, expires with the job).

## Placement and failure

- `ITranscodeExecutor` (built in step 1): `Prepare(job)` gives a run with its FFmpeg arguments, `Start(callbacks)` starts it, and the run reports progress and one exit, pauses, resumes and stops. The job carries what the builder needs (input, output paths, decision, `TranscodeOptions`, segment launch, the hardware the server chose), so a worker can resolve its own GPU and build its own arguments. `LocalTranscodeExecutor` is today's process code, unchanged; `WorkerTranscodeExecutor` comes in step 4.
- **Placement** (only with `Workers__Dispatch`): a worker with a free slot that can do what the decision needs (10-bit HEVC to keep HDR), least loaded first; a session stays on its worker across seeks; otherwise the server itself.
- **Slots:** each worker's slots come from its registration; its encodes are their own `IEncodeSource`, so `EncodeSlots` counts them apart from the server's `MaxGpuTranscodes` / `MaxCpuTranscodes`.
- **Failure:** three missed heartbeats (15 s) mark a worker gone; its jobs restart from the first segment not yet on the server, on another worker or locally, the way `RetryOnCpuAsync` restarts a failed GPU encode. A GPU failure on a worker retries on the CPU, as on the server.
- **Drain:** SIGTERM makes a worker stop taking jobs and hand its running ones back, so a Kubernetes rollout or a PC shutting down costs a pause, not an error.

## Not in this round

Live TV and timeshift (the server feeds ffmpeg through live pipes), DVR conversion, thumbnails, marker analysis, the music transcode cache and subtitle extraction run on the server as before. Batch jobs are the natural next step; live TV last.

## Steps

| Step | Done when |
| --- | --- |
| 1. Extract `Vora.Transcoding` | the server uses it with no change in behaviour: every transcoding and hardware test passes with at most a changed `using`, and the server image builds. **Done**, as two PRs: the code moves (#386), then the `ITranscodeExecutor` seam with `LocalTranscodeExecutor` |
| 2. `Vora.Worker` + image + CI | `docker run --device /dev/dri ghcr.io/axufuris/vora-transcode-worker self-test` lists the GPUs, runs the probes and a test transcode, prints a report; no server change |
| 3. Workers connect | with `Workers__Enabled` and a token, a worker registers, heartbeats and shows in `GET /api/admin/workers` and the logs; a disconnect is noticed; with it off nothing is listening |
| 4. Jobs on workers | with `Workers__Dispatch`, a transcode runs on a worker, seeks work, killing the worker moves the stream, none free means local; off means nothing changes. Proven with two Docker hosts. |

Each step is its own PR on main, merged before the next starts.

## Security

The join token gives a worker media paths and the right to upload segments: treat it like a password. Job tokens are scoped to one job and expire with it. Workers hold no database credentials. Use TLS (the usual reverse proxy) when workers connect over a network you do not trust.

## Kubernetes, briefly

One worker pod per GPU node: a DaemonSet with a `nodeSelector` for the GPU nodes, `/dev/dri` from the Intel or AMD device plugin (or `nvidia.com/gpu`), `Vora__ServerUrl` and `Vora__JoinToken` from a Secret, the media mounted read-only at the same path as the server (or a path mapping), and a `preStop` hook that drains. Any PC with Docker runs the same image with `docker run`.
