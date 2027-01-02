# Hardware acceleration

Which GPU decodes and encodes video, how Vora finds it, and what happens when it fails. Covers playback transcodes, the marker scan, scrub-bar thumbnails and DVR post-processing. The playback path itself is in [`docs/streaming.md`](streaming.md).

## The setting

`ServerSetting.HardwareAccelerationType` (`Auto`, `Nvidia`, `QuickSync`, `Vaapi`, `Rockchip`, `Amf`, `Off`; stored as an integer, sent as a string) picks the kind of GPU. `HardwareTranscodingDevice` picks which one: `Auto`, a CUDA index (`"0"`) for NVIDIA, a render node (`/dev/dri/renderD128`) for Intel and AMD on Linux, or a Direct3D adapter (`dxgi:1`, `DxgiAdapter`) for Intel and AMD on Windows. The older switches still apply on top:

| Switch | Gates |
|---|---|
| `UseHardwareAcceleration` | everything below; off means no GPU at all |
| `UseHardwareEncoding` | GPU encoding of playback and DVR transcodes (decode can stay on the GPU) |
| `AnalyzeUseHardwareDecode` | GPU decode in the marker scan |
| `VideoThumbnailUseHardwareDecode` | GPU decode for scrub-bar sprites |
| `MaxGpuTranscodes` | GPU encodes at once; past it a stream decodes on the GPU and encodes on the CPU. A session that copies the video (a remux, or one that converts only the audio) takes no GPU or CPU slot and runs without the GPU, and a seek restarting a transcode doesn't count itself (`TranscodeSlots`). Live TV and DVR encodes count too, see *Transcode limits* |

Every caller turns the setting into a concrete `HardwareAccelerator` (type, device, vendor, Vulkan interop) through `IHardwareCapabilityService.ResolveAsync`. **Never hard-code `-hwaccel cuda` or a device path**; build the flags with `HardwareArguments` (`InitDevices`, `Decode`, `InitAndDecode`, `DownloadScaled`).

## Transcode limits

`MaxGpuTranscodes` and `MaxCpuTranscodes` (0 is unlimited) cap the video **encodes** running at once, and everything that encodes counts against them, because each one takes a slot: a GPU's encoder runs only so many sessions at once (a GeForce card has a fixed number), and a CPU has only so many cores.

| Counted | Where |
|---|---|
| A playback transcode | `FFmpegTranscodeService` |
| A live TV channel converted to H.264 for a player that can't play it (`docs/iptv-and-dvr.md`) | `TimeshiftVideo` |
| A DVR recording being converted | `DvrPostProcessingWorker` |

An encode takes a GPU slot while there is one, then a CPU slot, then is refused: playback and live TV fail to start ("Maximum GPU and CPU transcodes reached"; live TV answers 503 with the reason) and a recording is left for the next pass, a minute on. Video that is **copied** takes no slot, and viewers who share one live session (`docs/iptv-and-dvr.md`) count as one encode. A restart of the same stream (a seek, a channel change, a retry on the CPU after the GPU failed) doesn't count itself, and a retry on the CPU is held to the CPU limit.

Each place that encodes keeps its own record of what it is running and reports it through `IEncodeSource` (the transcode dictionary, the live session registry, `DvrEncodes`), so nothing has to be kept in step and a stopped session can't leave a slot taken. `EncodeSlots` adds them up when a start asks. The start holds `IEncodeSlots.HoldAsync` from choosing a slot until it has registered its encode, so two starts at the same moment (every viewer reconnecting after a restart) can't both take the last slot.

**Transcode workers** (`Workers__Dispatch`, `docs/distributed-transcoding.md`) have slots of their own: a playback transcode placed on a worker never asks `IEncodeSlots` and is left out of the server's count (`FFmpegTranscodeService.RunningEncodes` skips it), and each worker's GPU and CPU slots are counted from the jobs the server gave it (`WorkerJobs.Loads`). A worker resolves its own GPU from the tests it ran at startup; the server only says whether to encode on a GPU (`UseHardwareAcceleration` and `UseHardwareEncoding`), decode on one, or use the CPU.

## Finding the GPU

`GpuDeviceDiscovery` lists what the container can see, once per process:

- **NVIDIA**: `nvidia-smi --query-gpu=index,name`; failing that the `/dev/nvidiaN` nodes; failing that a single GPU `0` when `libcuda.so.1` is present (WSL2 has neither `nvidia-smi` nor `/dev/nvidia0`, only `/dev/dxg` and the driver library).
- **Intel and AMD**: each `/dev/dri/renderD*`, named by the PCI vendor in `/sys/class/drm/<node>/device/vendor` (`0x8086` Intel, `0x1002` AMD). NVIDIA render nodes are left out: VAAPI can't drive them and CUDA wants an index, not a path.
- **On Windows** (a native install, [`windows-hardware.md`](windows-hardware.md)): NVIDIA from `nvidia-smi.exe` in `System32` (else on `PATH`), failing that a single GPU `0` when `nvcuda.dll` is in `System32`; Intel and AMD from DXGI (`DxgiAdapters`: `IDXGIFactory1::EnumAdapters1`, vendor `0x8086` / `0x1002`, software adapters and NVIDIA left out), named by the adapter, with `dxgi:<index>` ids, the index ffmpeg's `d3d11va` device takes.

**What a host can drive** (`HardwareHost`, `HardwareHosts.SupportedTypes`): Linux, so Docker, offers Auto, NVIDIA, Quick Sync, VAAPI, Rockchip and Off; Windows offers Auto, NVIDIA, Quick Sync, AMF and Off. `GET /api/settings/hardware` returns the list as `types`. A saved type the host can't drive (a Linux backup restored on Windows) resolves as Auto (`HardwareHosts.Drivable`), and **Test hardware** says so. The host is passed into `HardwareResolver` and `HardwareCapabilityService`, never read in the argument code, so tests pin both hosts on any OS.

`HardwareCapabilityService` then **test-encodes a 2-second `testsrc2` clip** (`HardwareProbe`) rather than trusting what exists. A probe proves the driver loads and the container user can open the device, which is what actually fails in the field.

| Probe | Arguments |
|---|---|
| NVIDIA | `-c:v h264_nvenc [-gpu N]` |
| Quick Sync | VAAPI device, `qsv=qs@va`, `format=nv12,hwupload,hwmap=derive_device=qsv,format=qsv`, `h264_qsv` |
| VAAPI | VAAPI device, `format=nv12,hwupload`, `h264_vaapi` |
| Rockchip | `-init_hw_device rkmpp=rk`, `format=nv12,hwupload,scale_rkrga=w=640:h=360:format=nv12`, `h264_rkmpp` (so the encoder and the RGA scaler are both proven) |
| Vulkan tone mapping (AMD only) | the transcode's `libplacebo` chain on an uploaded P010 frame |

**Auto** tries NVIDIA (only when an NVIDIA GPU was found), then Rockchip (only when `/dev/mpp_service` exists), then Quick Sync on each Intel node, then VAAPI on each node, and keeps the first that passes. A pinned device narrows it: a CUDA index tries only NVIDIA, a render node only that node. Results are cached per probe and per device; `HardwareDetectionWorker` resolves the saved setting at startup so the first stream doesn't wait, and logs the outcome. **Test hardware** (`POST /api/settings/hardware/test`) re-runs the probe fresh and replaces the cached result, so fixing permissions and pressing Test is enough.

## Transcode pipelines

`PlaybackArguments.Build` (in `Vora.Transcoding`, which `FFmpegTranscodeService.BuildFFmpegArguments` calls with the settings as `TranscodeOptions`) takes a `TranscodeHardware` (the accelerator plus whether it encodes). `TranscodeArgumentTests` pins the full argument list for every pipeline.

| | Decode | Filters | Encode |
|---|---|---|---|
| NVIDIA | `-hwaccel cuda -hwaccel_output_format cuda` | `scale_cuda`, `tonemap_cuda` (jellyfin-ffmpeg) | `h264_nvenc` / `hevc_nvenc` with `-forced-idr 1` |
| Quick Sync | `-hwaccel vaapi -hwaccel_output_format vaapi` | `scale_vaapi`, `tonemap_vaapi`, then `hwmap=derive_device=qsv` | `h264_qsv` / `hevc_qsv` with `-forced_idr 1` |
| VAAPI | same as Quick Sync | `scale_vaapi`, tone mapping per vendor | `h264_vaapi` / `hevc_vaapi` |
| CPU | none | `scale`, `zscale` + `tonemap` | `libx264` / `libx265` |

Quick Sync decodes and scales through VAAPI and maps to QSV only for the encoder; that is jellyfin-ffmpeg's default Linux path and lets both Intel pipelines share one filter chain. `-forced_idr 1` (QSV) and `-forced-idr 1` (NVENC) matter: without them the encoder turns the segment-boundary keyframes into plain I-frames that aren't flagged as keyframes, so the HLS muxer can only cut at the encoder's own GOP (250 frames, about 10 s) under a playlist that promises 4 s segments. NVENC ran that way until the flag was added; players coped by following the timestamps, but the playlist's timing was wrong. VAAPI and x264 turn a forced keyframe into an IDR frame on their own.

**Rate control** follows Jellyfin's per-encoder settings, with a target below the cap (`PlaybackArguments.RateArguments`; the cap is the session's `BandwidthKbps`, the target 85% of it, see `docs/streaming.md`):

| Encoder | Flags |
|---|---|
| NVENC | `-b:v target -maxrate cap -bufsize 2xcap` |
| VAAPI | `-rc_mode VBR -b:v target -maxrate cap -bufsize 2xcap` |
| Quick Sync | `-b:v target -maxrate cap -rc_init_occupancy 2xtarget -bufsize 4xtarget` (Intel's tuning for scene changes; H.264 at least 1 Mbps) |
| x264 / x265 | `-maxrate cap -bufsize 2xcap`: the encoder's own quality target (CRF) under the cap |

NVENC used to get no `-b:v`, and FFmpeg's `h264_nvenc` then aims at its default of 2 Mbps whatever the cap. The buffer was the cap times `TranscoderThrottleBuffer` (60 by default): 60 seconds of video, so the cap only held on average over a minute and one 4-second segment could carry many times the connection's speed. A 2-second buffer (Plex and Jellyfin use the same) holds each segment to at most 1.5x the cap.

**HDR tone mapping** depends on the GPU:

- **NVIDIA**: `tonemap_cuda`, or a download and CPU `zscale` chain on a stock FFmpeg.
- **Intel**: `tonemap_vaapi` on the GPU.
- **AMD**: `tonemap_vaapi` is an Intel driver feature. AMD maps the frame to Vulkan and tone-maps with `libplacebo`, then maps back to VAAPI. The startup probe checks that this works on the card (`HardwareAccelerator.HasVulkanInterop`); if not, the frame is downloaded, tone-mapped on the CPU and uploaded again, still decoding and encoding on the GPU.

`HdrTonemapQuality` / `HdrTranscodeDownscale` on Auto follow where the tone map runs: on the GPU they mean Quality and no downscale; on the CPU, Fast and a 1080p downscale (1080x1920 for a portrait picture).
The CPU tone map has three qualities: **Quality** is the full `zscale` to linear, `tonemap`, then BT.709 chain, accurate but slow on 4K even multi-threaded; **Fast** is one `zscale` colour-space conversion, well under real time at 1080p but brighter, with blown highlights; **Off** only converts the pixel format, so the picture looks wrong but encodes fastest. On the CPU the 1080p downscale happens on the GPU **before** the tone map, so the CPU only tone-maps 1080p frames.

**Keeping HDR instead** (when to is in `docs/streaming.md`) needs a GPU that encodes 10-bit HEVC.
- **The test:** after the H.264 test passes, a second 2-second probe encodes `format=p010le` with `hevc_nvenc` / `hevc_qsv` / `hevc_vaapi -profile:v main10` (`HardwareProbe.Hdr10Bit`). Its result is `HardwareAccelerator.EncodesHdr`, cached like the others. **Test hardware** says whether it passed. Older GPUs that encode H.264 but not 10-bit HEVC keep tone-mapping.
- **The pipeline** stays 10-bit on the GPU and skips the tone map: `scale_cuda=…:format=p010le` (NVIDIA), `scale_vaapi=…:format=p010` then `hwmap` to QSV (Intel), `scale_vaapi=…:format=p010` (AMD, with no Vulkan device). The encoder gets `-profile:v main10 -color_primaries bt2020 -color_trc smpte2084` (`arib-std-b67` for HLG) `-colorspace bt2020nc -color_range tv`, so the player sees an HDR stream. Static HDR10 metadata and Dolby Vision or HDR10+ dynamic metadata are not carried over.
- **Pinned by** `HdrKeepingArgumentTests`: all three GPUs, plus the fallbacks to tone-mapped H.264 (a GPU that failed the test, the CPU, decode-only).

**What gets tone-mapped** is decided by the video track's `HdrType`, which `HdrClassifier` (`Vora.Infrastructure/Analysis/`) sets when a file is scanned. It looks at the stream's transfer and, for Dolby Vision, at the configuration record's base layer (`dv_bl_signal_compatibility_id`):

| Stream | `HdrType` |
|---|---|
| PQ (`smpte2084`) | `HDR10`, or `DoVi/HDR10` with Dolby Vision (profile 8.1, 7) |
| HLG (`arib-std-b67`) | `HLG`, or `DoVi/HLG` with Dolby Vision (profile 8.4, e.g. iPhone video) |
| Tagged SDR (`bt709`, `smpte170m`, …) with a Dolby Vision base layer | none: the picture is SDR, nothing to tone-map |
| Dolby Vision profile 5 (compatibility 0), or untagged | `DoVi` |

The profile number itself is stored apart from the label (`MediaVideoTracks.DolbyVisionProfile`), and decides which players are shown Dolby Vision (`docs/dolby-vision.md`).

The SDR row is issue #145. A YTS re-encode kept the Dolby Vision record but not the Dolby Vision data, and its picture is tagged `bt709`. Labelled `DoVi`, it was sent to `tonemap_cuda`, which refused it ("No DOVI metadata and unsupported input transfer characteristic: bt709"), and no frame came out. Because a file is only re-read when it changes, a source still labelled plain `DoVi` is probed again (`HdrClassifier.ProbeAsync`) when a transcode starts, and that run uses what the probe finds. A `DoVi/HLG` file used to be labelled `DoVi`, so screens that show HLG but not Dolby Vision transcoded it for nothing.

**HLG on NVIDIA** is scaled on the GPU and tone-mapped on the CPU: `tonemap_cuda` turns HLG almost black whatever its options (measured with jellyfin-ffmpeg 7.1.4). With the Auto settings that also means 1080p output and the Fast tone map.

**A video stored on its side** (`SourceIsTurned`, `docs/streaming.md`) takes the CPU filter path, since FFmpeg turns only frames in system memory; the GPU still decodes and encodes, and a stream that keeps HDR is handed over as `p010le`.

**Burned-in subtitles** keep decode and encode on the GPU but draw on the CPU: the decoder hands frames to system memory, a `-filter_complex` graph scales, tone-maps and overlays the subtitle (`docs/subtitles.md`), and VAAPI gets `format=nv12,hwupload` back while QSV takes the CPU frames directly.

A **remux** (`-c:v copy`) never touches the GPU.

## Rockchip

The RK35xx video processor, through jellyfin-ffmpeg's `rkmpp` and RGA (`GpuDeviceDiscovery.FindRockchip`: `/dev/mpp_service`, one `GpuDevice` of vendor `Rockchip`; the board's `/dev/dri` nodes, whose vendor isn't a PCI one, are then left out of the list). The kernel must be Rockchip's vendor one. **Not run on hardware yet**: built from jellyfin-ffmpeg's own options and Jellyfin's pipeline, with the argument lists pinned by `RockchipArgumentTests`. A failure ends in the CPU retry below.

- **Playback:** `-hwaccel rkmpp -hwaccel_output_format drm_prime`, `scale_rkrga` (to `nv12`), `h264_rkmpp` / `hevc_rkmpp`; `-rc_mode VBR` with a bitrate cap, `-rc_mode CQP -qp_init 23` without.
- **HDR:** the encoder is 8-bit, so a transcode never keeps HDR (`EncodesHdr` is false and no 10-bit probe runs). RGA scales to `p010` (downscaled to 1080p by the usual HDR rule), then `hwdownload` and the CPU `zscale` tone map.
- **Burn-in and decode-only:** the chip only encodes; decode and filters run on the CPU, since 10-bit frames brought back from the chip arrive in a packed format the CPU filters can't read.
- **Live TV** `-rc_mode CQP -qp_init 28`, **DVR** the same after deinterlacing, **marker scan** `scale_rkrga` then `hwdownload`, **thumbnails** `-hwaccel rkmpp`.
- **Container:** `/dev/mpp_service`, `/dev/rga`, `/dev/dri`, `/dev/dma_heap`; both entrypoints add `vora` to each node's group.

## When the GPU fails

A GPU transcode that exits with an error now restarts on the CPU instead of leaving the session waiting for a segment that never comes. In `OnFFmpegExited`, a non-zero exit of the session's current launch (not one Vora killed for a seek or a stop) clears `TranscodeContext.Hardware` and sets `RetryingOnCpu` before the process leaves `_activeTranscodes`, so segment waiters keep waiting. `RetryOnCpuAsync` then relaunches on the CPU from the first segment not yet on disk. The session stays on the CPU for later seeks. A CPU failure is not retried.

Every launch gets an id from a process-wide counter, and the exit handler removes only its own process from `_activeTranscodes` (`TryRemove` by key and value). A killed process's late `Exited` event therefore can't remove the launch that replaced it.

On a **transcode worker**, a GPU transcode that fails retries on that worker's CPU when it offers a CPU slot, else on this server's CPU (through `IEncodeSlots`, held to the CPU limit), from the first segment not yet uploaded (`MoveOffWorkerAsync`); the worker uploads what it finished before it reports the failure. Playback info shows it as moved to the CPU, as on the server.

The marker scan, thumbnails and DVR post-processing already retried a failed hardware pass on the CPU; they now decode on the resolved GPU instead of always CUDA (thumbnails used `-hwaccel auto`), and the DVR worker uses the resolved encoder instead of the first one FFmpeg was built with (it picked NVENC on Intel machines) and retries on the CPU too.

## The container

**arm64.** Release and QA images are also built for `linux/arm64` (`deploy-prod.yml`, `deploy-qa.yml`). The Dockerfile's .NET and React stages run on the build machine's own platform (`--platform=$BUILDPLATFORM`) and produce portable output, so only the final stage's package installs run under QEMU, a few minutes. NVIDIA, Quick Sync and VAAPI don't exist on ARM; without a Rockchip chip Auto finds nothing and Vora transcodes with `libx264` (checked on an emulated arm64 build: a 10-bit HEVC file played in Edge as a CPU H.264 transcode). The arm64 jellyfin-ffmpeg carries Rockchip's `rkmpp` decoders and encoders and the RGA filters, used as in *Rockchip* below.

jellyfin-ffmpeg ships the Intel (`iHD`, `i965`) and AMD (`radeonsi`) VA-API drivers, Intel's oneVPL runtime, and Mesa's Vulkan drivers, so the image needs nothing extra. The host passes the render nodes in (`--device=/dev/dri`). `entrypoint.sh` adds `vora` to the group that owns each render node (creating `vora-gpu-<gid>` when the GID has no name), runs the app with `gosu vora` so those supplementary groups apply (`gosu vora:vora` drops them), and warns at startup about a node `vora` still can't open, such as one owned by root's group.

## Admin UI

Settings → Playback and the Setup Guide's Playback step share `HardwareAccelerationPicker`: a type select whose Auto option says what was detected (`GET /api/settings/hardware`), only the types the host can drive (`types`; a saved type it can't drive stays listed, marked as not available with Auto used), a device select filtered to what the chosen type can drive, each GPU named by maker, and **Test hardware**, which tests the unsaved choice. The Setup Guide leaves Off out because its switch covers it.

## Testing on real hardware

The argument tests run in CI, but Quick Sync, VAAPI and the AMD Vulkan path only run on a real Intel or AMD GPU. Before relying on a change here, run **Test hardware** and play an HDR file on such a machine, and read the `Hardware test:` and `FFmpeg transcode launched` log lines.
