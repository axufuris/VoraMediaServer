# Windows hardware transcoding

**Status: built (2026-12-16).** NVIDIA in step 5, Intel Quick Sync and AMD AMF in step 10 of [`windows-installer.md`](windows-installer.md). Quick Sync is proved on an Intel UHD 770, also from session 0 as a service; **AMF is beta**: built and pinned by argument tests, waiting for testers with AMD hardware. A Windows install, server or [transcode worker](windows-worker.md), does what Docker does (see [`hardware-acceleration.md`](hardware-acceleration.md)): GPU decode, scale, tone map and encode on NVIDIA, Intel and AMD, with the CPU as the fallback.

**One piece of work for both.** GPU discovery, the hardware tests and the ffmpeg arguments live in `Vora.Transcoding`, shared by the server and `Vora.Worker`. The worker's `self-test` is the quickest way to prove a machine.

## Rules

- `HardwareArguments` stays the **only** place device and decode flags are built, and the resolved accelerator picks them (`CLAUDE.md`: never hard-code `-hwaccel cuda`). The Linux branches were not edited.
- **Windows is told apart by the device, not by the OS.** An Intel or AMD accelerator on Windows carries a Direct3D adapter id, `dxgi:<index>` (`DxgiAdapter`, `HardwareAccelerator.OnDirect3D` / `QuickSyncOnWindows`); a Linux one carries a render node. So the argument code never asks `OperatingSystem.IsWindows()`, the Windows argument lists are pinned by tests that run on Linux CI (`WindowsGpuArgumentTests`), and a worker's accelerator crosses the hub unchanged (`WorkerAccelerator` already carries the device). Only discovery asks the OS.
- The failure path stays: a GPU transcode that exits with an error restarts on the CPU (`RetryOnCpuAsync`), or on a worker moves off it.

## Discovery

`GpuDeviceDiscovery.Discover` on Windows:

- **NVIDIA:** `nvidia-smi.exe` from `System32` (else `PATH`), failing that one GPU `0` when `nvcuda.dll` is in `System32` (`FindNvidiaGpusOnWindows`). Ids are CUDA indexes, as on Linux.
- **Intel and AMD:** `DxgiAdapters` calls `CreateDXGIFactory1` and walks `IDXGIFactory1::EnumAdapters1` / `IDXGIAdapter1::GetDesc1` through P/Invoke and the COM vtable (slots 12 and 10; the description's vendor id at byte 256, flags at 304). Software adapters (flag 2), the *Microsoft Basic Render Driver* (`0x1414`) and NVIDIA are left out. Each adapter becomes `GpuDevice("dxgi:<index>", <adapter name>, Intel | Amd)`. DXGI, not WMI, because the index **is** the one ffmpeg's `d3d11va` device takes.
- **The index depends on the session.** On Andy's PC the UHD 770 is `dxgi:1` in the desktop session (the RTX 5080 drives the screen) and `dxgi:0` from session 0. The server's device list and its ffmpeg runs come from the same service, so they agree; leave the device on Auto unless the PC has two Intel or two AMD adapters.
- A native failure (`DllNotFoundException`, `EntryPointNotFoundException`, `SEHException`) means no adapters, never a crash.

`HardwareResolver`: Auto tries NVIDIA, then each Intel adapter as Quick Sync, then each AMD adapter as AMF (after the Linux candidates, which never exist on Windows). A `dxgi:N` device setting is tried as it is. Choosing Quick Sync picks the first Intel adapter, AMF the first AMD one. `HardwareHosts`: Windows offers **Auto, NVIDIA, Quick Sync, AMF, Off**; `Vaapi` and `Rockchip` are never offered there, `Amf` never on Linux, and a saved type the host can't drive resolves as Auto.

## Intel (Quick Sync)

VAAPI does not exist on Windows, so this is its own pipeline, proved piece by piece on the UHD 770 with the bundled jellyfin-ffmpeg 7.1.4:

| | Arguments |
|---|---|
| Devices | `-init_hw_device d3d11va=dx:<index> -init_hw_device qsv=qs@dx -filter_hw_device qs` |
| Decode, frames kept on the GPU | `-hwaccel qsv -hwaccel_output_format qsv -hwaccel_device qs` |
| Decode for CPU filters (burn-in, thumbnails, a CPU encode) | `-hwaccel d3d11va -hwaccel_device dx`, frames come back to memory. `-hwaccel qsv` without an output format still hands out GPU frames and breaks CPU filters. |
| Scale | `vpp_qsv=w=W:h=H:format=nv12` (`p010` when keeping HDR); `ScaleTarget.QuickSync` writes `w=-1` for a height-only size, because `vpp_qsv` refuses `-2` |
| HDR to SDR | `vpp_qsv=…:format=nv12:tonemap=1`, as bright as the CPU's `zscale` + hable chain (`WindowsQuickSyncFileTests` holds them within 25 luma levels). `tonemap_opencl` was tried and shifted blue to cyan. |
| Keep HDR | `vpp_qsv=…:format=p010` into `hevc_qsv -profile:v main10` with the HDR10/HLG flags |
| Burn-in | CPU overlay, then `format=nv12` into `h264_qsv` |
| Marker scan download | `vpp_qsv=w=-1:h=H:format=nv12,hwdownload,format=nv12` |
| Encoders, rate control | `h264_qsv` / `hevc_qsv` with Linux's presets, `-forced_idr 1` and `RateArguments`' Quick Sync case |
| Test hardware | `testsrc2` through `format=nv12,hwupload=extra_hw_frames=64,format=qsv` into `h264_qsv`; `p010le` into `hevc_qsv` for the 10-bit test |

Live TV (`TimeshiftVideoArgumentsBuilder`) and DVR (`DvrPostProcessingWorker`) feed `format=nv12` frames from memory to the same encoders, on the adapter the device flags name. Many desktops switch the Intel graphics off in firmware when a graphics card is fitted; **Test hardware** says to check that.

## AMD (AMF, beta)

- Devices `-init_hw_device d3d11va=dx:<index> -filter_hw_device dx`, so the encoder opens on that adapter; decode `-hwaccel d3d11va -hwaccel_device dx` into memory (`HardwareArguments.KeepsFramesOnGpu` is false for AMF). The bundled ffmpeg has no `scale_d3d11` or AMF scaler, so scaling, tone mapping and burn-in run on the CPU between a GPU decode and a GPU encode, which is where the cost is.
- Encoders `h264_amf` / `hevc_amf` with `-usage transcoding -quality balanced` (speed / quality follow the transcode quality setting). HEVC adds `-header_insertion_mode idr -gops_per_idr 1` so every HLS segment starts with its headers. No bitrate cap: `-rc cqp -qp_i 23 -qp_p 23`; with one: `-rc vbr_peak -b:v <target> -maxrate <cap> -bufsize <2x cap>`.
- HDR tone maps on the CPU: an AMF encoder counts as unable to tone-map on the GPU, so `HdrTonemapQuality` / `HdrTranscodeDownscale` Auto pick the CPU choices (1080p). **Keep HDR** feeds `format=p010le` to `hevc_amf -profile:v main10`, when the 10-bit test passed.
- Test hardware: `testsrc2` as `nv12` into `h264_amf`, then `p010le` into `hevc_amf -profile:v main10`. Live TV and DVR use the same encoders with `-rc cqp`.
- Playback info names the decoder *Direct3D 11* and the encoder *AMD AMF*.

## HDR

| | Tone mapping | Keep HDR |
|---|---|---|
| NVIDIA | `tonemap_cuda` on the GPU | `hevc_nvenc` main10 |
| Intel | `vpp_qsv tonemap=1` on the GPU | `hevc_qsv` main10 from `p010` |
| AMD | CPU `zscale` chain, GPU decode and encode | `hevc_amf` main10 from `p010le` |

## Settings and clients

- `HardwareAccelerationType.Amf = 6` (`Rockchip = 5` took 5). The column is an integer, so existing values never move; at the HTTP boundary it is a string. Windows Intel reuses `QuickSync`: the type says which encoder, the device says the plumbing.
- The web: `Amf` in the `HardwareAccelerationType` union, *AMD AMF (beta)* in the picker with only AMD adapters under it, adapters shown as *Intel(R) UHD Graphics 770 · adapter 1* (`deviceLabel`), and the Setup Guide and Core settings wording naming NVIDIA, Intel and AMD on a Windows install.
- The worker hub reads `WorkerAccelerator.Type` with a strict string-enum converter, so a worker sending `Amf` needs a server that knows it; versions must match anyway, and the connect check refuses a mismatched worker with the reason.

## Running as a service

A service has no desktop session. Proved on Andy's PC with the worker's `self-test` (GPU list, both Quick Sync tests, a Quick Sync HLS transcode, 3 of 3 segments): as `SYSTEM` from a scheduled task, and as a real Windows service under the virtual account `NT SERVICE\VoraQsvTest`. NVENC passed the same way in step 4. AMF from session 0 is for the testers. Remote Desktop sessions can hide the real GPU; do not test through RDP.

## Testing

- **Argument pins, every OS:** `WindowsGpuArgumentTests` (both pipelines, scale, HDR both ways, burn-in, decode-only, Live TV, DVR, the marker scan and thumbnails, the probes, Playback info, DXGI filtering, `dxgi:` parsing, Auto order and the Test hardware messages), beside `TranscodeArgumentTests`, `HdrKeepingArgumentTests` and `RockchipArgumentTests`.
- **Real Intel hardware:** `WindowsQuickSyncFileTests` runs the arguments Vora builds through jellyfin-ffmpeg on the first Intel adapter DXGI reports, and is skipped elsewhere (CI's Windows runner has no GPU): SDR scale, HDR tone map against the CPU, HDR10 kept as Main 10, a burned-in PGS subtitle, the marker scan and thumbnail decodes, Live TV and a DVR recording, and both hardware tests.

| Vendor | Machine | Status |
|---|---|---|
| NVIDIA | Andy's PC, RTX 5080 | proved (step 5), also from session 0 |
| Intel | Andy's PC, UHD 770 (12th/13th generation iGPU) | proved (step 10): file tests, worker self-test as a user, as `SYSTEM` and as a virtual service account |
| AMD | a recent Radeon and an AMD iGPU | **testers** |

Exit criteria for dropping AMF's beta label: on an AMD PC, Test hardware passes as a service, an SDR and an HDR file play transcoded and with burned-in subtitles, and a killed ffmpeg recovers on the CPU.
