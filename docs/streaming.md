# Streaming

How a play request becomes bytes: the path decision, the session, the HLS output and watch state. How subtitles reach the screen is in [`docs/subtitles.md`](subtitles.md); which GPU transcodes, and the CPU retry when it fails, is in [`docs/hardware-acceleration.md`](hardware-acceleration.md).

## The pipeline

```
POST /api/streaming/start        → BestPathDecisionManager picks part + tracks + strategy
                                   StreamManager creates a StreamSession
                                   returns StreamUrl
GET  /api/streaming/play/{id}?t= → DirectPlay: serves the file
                                   otherwise: starts FFmpeg, redirects to the playlist
GET  /api/streaming/hls/s/{token}/{file} → playlist and segments

GET  /api/streaming/sessions/{sessionId}/subtitle/{trackId}.vtt
                                 → text subtitle, from the cache a scan warmed
                                   (extracted on demand if it isn't there yet)
GET  /api/streaming/play/{id}/subtitle/{trackId}.vtt?t=
                                 → the same, by the play token, for a Cast receiver
```

`FFmpegTranscodeService` decides every launch, seek, pause and stop, and runs FFmpeg through `ITranscodeExecutor` (in `Vora.Transcoding`). `LocalTranscodeExecutor.Prepare` builds the arguments (`PlaybackArguments.Build`, with `TranscodeOptions` read from the settings at each launch) and the run's `Start` starts the process; the run reports FFmpeg's progress lines and exactly one exit (code, stderr, whether Vora stopped it), writes the pause and resume keys, and kills the process. With `Workers__Dispatch` on, a session may run on a **transcode worker** instead (`WorkerTranscodeExecutor`, chosen before a local slot is taken and kept across seeks): its arguments, and so the launch log line and Playback info, arrive when the worker starts it, pause, resume and stop go to the worker, and its finished segments are uploaded into this folder under the same names before it reports its exit, so everything below works unchanged. A worker that leaves hands its sessions back, and they restart from the first segment not yet here (`docs/distributed-transcoding.md`).

`/play` and the HLS route are **not** `RequireAuthorization`. They are gated by short-lived HMAC tokens from `IStreamingTokenSigner`, so a `<video src>` works without carrying an auth header. `/start`, `/start-extra`, and the subtitle route are authenticated normally; its play-token copy under `/play` is for a Cast receiver (`docs/subtitles.md`).

**Once its token checks out, `/play`, the HLS route and the play-token subtitle answer with `Access-Control-Allow-Origin: *`.** A Chromecast's receiver page runs on Google's origin and fetches an HLS playlist, its segments and text tracks by script, so without the header the browser hid every answer and every Remux or Transcode cast from the Android app failed with `LOAD_FAILED` (a Direct Play file, read by the video element, still played). The token is in the address and no cookie or header is involved, so the header gives a page nothing its address did not already give it. A refused token gets no header. `PlayEndpointTests`, `HlsSegmentEndpointTests` and `PlaySubtitleEndpointTests` pin it.

**HEAD on `/play`** runs the same token and session checks. A DirectPlay session answers with the file's headers (length, type, `Accept-Ranges: bytes`) and no body; a session that streams through HLS answers 405 with `Allow: GET` and starts nothing, because the GET starts FFmpeg. The route used to be GET-only, so a HEAD fell through to the web app's `index.html`. Any unknown `/api/...` path or method is now a 404, not the web app (`MapFallback("/api/{**rest}")` ahead of `MapFallbackToFile`).

**A DirectPlay answer is the library file itself** (`LibraryFileResult`, which also serves music and the source a transcode worker reads). A symlink is served from its final target (`LinkedFiles.FinalPath`): ASP.NET checks a byte range against `FileInfo.Length`, which on Linux is the link's own length, so every ranged request for a link into a debrid or rclone mount answered 500 while a remux of the same file played. The type comes from the library file's name (`DirectPlayContentType`: `video/mp4` for `.mp4`, every scanned extension covered), because the address has no extension and AVPlayer on iPhone, iPad and Apple TV never starts a file sent as `application/octet-stream`.

**A GET on `/play` holds the answer until the first segment exists** (up to 30 s), so the player's first segment request finds it. A player whose playlist request times out asks again: hls.js gives up after 20 s and tries three times. **The same request asked again joins the transcode already making it** (`JoinSameTranscodeAsync`): the source and every field of the decision match (`RequestKey`), it is still running, and it is either under a minute old or has written the segment asked for. Anything else stops it and starts a new one, as before. Before this, every retry killed the run that was about to deliver and started a cold one at the same place. A 4K remux whose first segment took about 20 s from a cold disk (read over HTTP by a transcode worker) never played: three runs started and were killed 20 s apart, and the player gave up. A run that has written nothing in a minute is not joined, so asking again still replaces a stuck one.

The subtitle route is deliberately **off the video path**. Nothing about starting or serving the stream depends on it, so a slow extraction can't stall or time out playback.

## The decision

`BestPathDecisionManager.DetermineBestPathAsync` scores every (part × audio track) combination against the client's declared capabilities and the server's transcode settings, then takes the lowest penalty. Each option carries a `StreamStrategy` (`DirectPlay` / `Remux` / `Transcode`) plus separate `VideoStrategy`, `AudioStrategy`, and `SubtitleStrategy` strings, because the three can disagree — a session can copy video and transcode audio.

**Which audio track plays, and how it gets there, is in [`docs/track-selection.md`](track-selection.md):** what a client reports about its audio output, what each streaming profile does with it, the scoring weights, why a browser sometimes gets the stream repackaged, and the matrix test that checks every combination. Containers are compared by family (`ContainerFamily`), because the scanner stores the file's extension and a client may list any name of a format: MP4 is `mp4` / `m4v` / `mov` / `3gp`, MPEG-PS is `mpg` / `mpeg` / `vob`, MPEG-TS is `ts`, and M2TS is `m2ts` / `mts`, kept apart from `ts` because its packets are 192 bytes and not every player that reads `.ts` reads it. `mkv` and `webm` stay apart too: Roku plays one and not the other. `Remux` is always delivered as HLS and says so in `TargetContainer`, and both `/start` and `/decision` return `audioTrackPosition` for clients that switch tracks themselves, and `subtitleTrackPosition` for the subtitle (an image subtitle a client draws itself is in [`docs/subtitles.md`](subtitles.md)).

`OutputResolution` / `OutputHdrType` are what the client actually receives, distinct from the source part's `Resolution` / `HdrType`. A 4K HDR source under `HdrTranscodeDownscale = Always` becomes 1080p SDR, and the player badges, admin Now Playing, and Watch History all read the output values so the UI doesn't claim 4K.

**Scoring compares ladder heights, not raw ones.** A client's reported playback ceiling need not be a rung — for example, a native player may report 1344. `VideoResolution.Deliverable` reduces it to the rung below (1344 → 1080), and `qualityLossPenalty` scores against that. Scored raw, a 4K transcode looked like a perfect fit while a 1080p part that direct-plays was penalised for missing 1344, so the server burned a GPU transcode to deliver the 1080p already on disk. A part's height for scoring is its widescreen class (`OutputSize.HeightClass`: 3840x1540 is 2160, a 1080x1920 phone video 1080), so a wide film scores like the "4K" its label says.

The capability test is against the client's **declared playback box** (`OutputSize.PlaybackBox`: `requestedMaxWidth` x `requestedMaxResolution`; when no width is sent, the cinema (DCI) width of the height, so 4096x2160 when neither is). A source needs a transcode when its long side is longer than the box's or its short side is taller (`FitsPlayback`), so a portrait phone video is measured the right way round and a 4096-wide camera or DCI file is not converted for a client that set no width. A width the client sent is a real limit. That box is what the player can decode or what the viewer picked. A conversion is still sized into the widescreen `OutputSize.ClientBox`. Each option logs `ClientMaxHeight` / `DeliverableHeight` / `OutputHeight` in `EvaluatedOptions` so a report of this class answers itself.

**The screen is a hint, not a limit** (issue #150; PR #158 found it). A client may also send its screen as `displayWidth` / `displayHeight` (`DisplayHint`). The screen never makes the video need a transcode, because a browser can decode a 4K file and scale it down itself. It is used in two places:
- **Sizing a transcode that has to happen anyway** (codec, HDR display, bitrate, burn-in): the output box is the client box narrowed to the screen (`OutputSize.ScreenBox`).
- **Judging "the same result" between versions:** the heavy `qualityLossPenalty` scores against the screen's rung, so a 4K version that would have to be converted is no better than a 1080p file that plays on a 1080p screen. A light `beyondScreenPenalty` (1 per line between the delivered height and the client box's rung, above the screen) keeps each profile's "the largest version that plays wins". Without a screen hint the two boxes are the same and nothing changes.

A 3832x1640 HDR film on a 1440p HDR monitor is copied with only its DTS audio converted. On a 1440p SDR monitor it is tone-mapped at 2560x1096 (9.6 Mbps) rather than at its own size (17.7 Mbps).

## Output size and bitrate

Every decision works from the **measured** picture (`MediaVideoTrack.Width` / `Height` / `FrameRate`, read by ffprobe at scan time; `OutputSize.Source`). The part's `Resolution` comes from the file name (`1080p`, `4k`), so it is only a fallback: before sizes were stored, a 4K file with no tag in its name was treated as 480p and a transcode of it came out 853x480. A part scanned before the columns existed is probed once when it is next decided on (`StreamManager.FillVideoGeometryAsync` → `IMediaAnalyzerService.ReadVideoStreamsAsync`, a 30-second-capped `ffprobe -select_streams v`), saved, and never probed again; the same probe corrects a bare `DoVi` label (`docs/hardware-acceleration.md`) and reads the sample entry of an HEVC track in an MP4, M4V or MOV file scanned before it was stored (`MediaVideoTrack.CodecTag`, see below). **A video stored on its side** (a phone held upright: `MediaVideoTrack.Rotation` 90, 180 or 270, null = not read yet) is filled by that probe too for MP4, M4V and MOV. The decision works from the upright size (`PictureTurn.Displayed`), never copies such a video into HLS, because MPEG-TS drops the mark and it would play on its side, and `PlaybackDecisionVM.SourceIsTurned` makes the transcode (here or on a worker) turn it on the CPU. There is no backfill job: a title or extra that is never played is never probed.

**Size** (`OutputSize.Fit`, the same rule as Jellyfin's `GetFixedOutputSize` and Plex's `videoResolution` box): the picture is fitted inside the client's box, keeping its shape, never enlarged, at most 4096 on a side, in even numbers. The box is narrowed by `HdrTranscodeDownscale = Always` (1920x1080) and, when a bandwidth limit applies, by the widest picture that limit carries (`MaxWidthForBitrate`, Jellyfin's ladder in H.264 terms per frame: 1280 up to 6 Mbps, 1920 up to 13.5, 2560 up to 28). The result is `OutputWidth` / `OutputHeight` on the decision and the session, and the transcoder scales to exactly that size (`ScaleTarget`), or not at all when it equals the source. Issue #145's 3840x1540 film on a 2560x1440 screen is 2560x1026; it used to be 3590x1440, wider than the screen. An ultrawide 3440x1440 screen gets 3440x1380.

**Bitrate** (`VideoBitrate.For`): the source's video bitrate, then
- scaled by the smaller picture, as pixels^0.75 (larger frames need fewer bits per pixel; Plex and Jellyfin keep the source bitrate when they shrink a picture);
- raised for the less efficient output codec (HEVC → H.264 x1.67, AV1 → H.264 x2; never lowered) and for 10-bit → 8-bit (x1.5 to x1.05 by bitrate), with Jellyfin's floors for low-bitrate sources and no codec scaling from 30 Mbps;
- capped by a `BandwidthOptimized` ladder and at 400 Mbps.

The source's video bitrate is ffprobe's `bit_rate` for the stream, else the Matroska `BPS` / `BPS-eng` statistics tag. When neither is known, the file's overall bitrate is used instead. A stream bitrate higher than the whole file's is impossible, so it is stored as unknown (`StreamBitrates.Within`, applied when a file is analysed and in Playback info). Re-encoding tools often copy the old statistics tags into the new file: a 1080p remux re-encoded to 3.7 Mbps HEVC kept a 24 Mbps `BPS` tag, and its transcodes aimed at 40 Mbps of H.264. Jellyfin trusts that tag. The folded migration cleared the impossible values already stored (`docs/database.md`).

The encoder **aims at 85% of any bandwidth limit** and its peak cap is the target / 0.85, never above the limit. Plex and Jellyfin aim at the cap itself, so a segment can run past the connection; the headroom keeps the player's buffer filling. `BandwidthKbps` on the session is the peak cap (what upload accounting adds up); the transcoder recovers the target as 85% of it (`VideoBitrate.TargetFromCap`). Encoder flags are in `docs/hardware-acceleration.md`.

**Measured connection** (`ConnectionLimit`). The web client downloads a sample from `GET /api/streaming/bandwidth-sample?kb=` (random bytes, so compression cannot flatter it), 512 KB and then one sized to take about a second (`utils/connectionSpeed.ts`). It does this when the client opens and then hourly, never while a stream starts, and sends the result as `measuredBandwidthKbps`. Under Client Preference and Bitrate, 80% of it becomes the bitrate limit when it is lower than the others ("Measured Connection"). A figure of 300 Mbps or more sets no limit. Direct ignores it, because its promise is to convert only when nothing plays. The viewer's own bitrate pick and the remote and upload limits still apply in every profile, to extras as well as titles (`StreamManager.BandwidthLimitAsync`). When other remote streams have used up the upload, a new remote stream is still limited, to `UploadFloorKbps` (1.5 Mbps, about 960x540) or the whole upload if that is smaller; a remaining 0 used to read as no limit at all.

Native clients should send `requestedMaxWidth` beside `requestedMaxResolution` only for a real limit (a decoder that cannot take 4K, or the viewer's pick); without the width the server assumes a widescreen box. The screen goes in `displayWidth` / `displayHeight`. The web client's **Maximum resolution → Original** sends no limit (the default box is 3840x2160) and the screen, in physical pixels, as the hint. A picked resolution sends that height and its widescreen width as the limit.

## Keeping HDR in a transcode

A transcode used to tone-map every HDR source to SDR H.264. It now keeps HDR10 or HLG as 10-bit HEVC when all of these hold (`BestPathDecisionManager.WhyHdrIsNotKept`):
- **Server:** Keep HDR when transcoding is on (`ServerSetting.PreserveHdrInTranscodes`, default on), and HEVC Video Encoding is not Never (HEVC sources only allows it for an HEVC source).
- **GPU:** the transcoding GPU passed the 10-bit HEVC test (`HardwareAccelerator.EncodesHdr`, `docs/hardware-acceleration.md`), and hardware encoding is on.
- **Player:** it shows the format (`SupportedHdrFormats`; HDR10+ and Dolby Vision with an HDR10 or HLG base qualify as that base), plays HEVC and takes it in HLS, and has no 8-bit limit.
- **No subtitle is burned in** (the overlay runs on 8-bit frames).

A kept transcode has `TargetVideoCodec = "hevc"` and `OutputHdrType` HDR10 or HLG. Its bitrate is HEVC's (`VideoBitrate`: no H.264 codec or bit-depth factor), and the bitrate ladder for the width is HEVC's. `HdrTranscodeDownscale = Always` does not apply to it, because that setting exists to make tone mapping cheaper. When HDR is not kept, the reason says why ("HDR10 is tone-mapped to SDR because the server has no GPU that encodes 10-bit HEVC").

The transcoder checks again with the hardware it actually got (`FFmpegTranscodeService.KeepsHdr`): a session that falls to the CPU (the GPU limit reached, or the retry after a GPU failure) is tone-mapped to SDR H.264 and logged. A Dolby Vision profile 5 file has no base layer to keep and is tone-mapped as before.

## The transcode directory is flat, namespaced by filename

There is no per-session directory. Everything for a session lands in one directory (`ServerSetting.TranscoderTempDirectory`, default `/transcode`) and is namespaced by a **filename prefix**: the transcode key, which is `session.ExtraId ?? session.MediaItemId` — an extra transcodes under its own id so its stream can't collide with its parent movie's.

```
{key}.m3u8              VOD playlist, written up-front from the segment plan
{key}_{n}.ts            segments: 4 seconds when encoding, cut at the file's keyframes when copying
{key}_{n}.part          a copied segment FFmpeg is still writing (never served)
_ffmpeg_{key}.m3u8      FFmpeg's own internal playlist (encoding)
_ffmpeg_{key}.list      the copied segments FFmpeg has finished, one per line (copying)
```

The **subtitle cache** is deliberately *not* in here — it lives in a `subcache/` subdirectory, is keyed on content rather than session, and is served by its own route (see below). A segment uploaded by a transcode worker is written as `{key}_{n}.{job id}.ts.tmp` and renamed, so it is whole or absent; the cleanup's `{key}_*.ts.tmp` pattern removes one left behind.

`GET /api/streaming/hls/s/{token}/{fileName}` serves a file only when **`fileName.StartsWith(<the prefix the token signs>)`** and the extension is one of `.m3u8`, `.ts`, `.m4s`, `.mp4`, `.vtt`. That is the whole authorization model for session output.

Two consequences to keep in mind when adding a new artifact:

- **Name it `{key}…`** or it is unreachable.
- **Don't end the name with `_<integer>`.** `TryParseSegmentRequest` reads `{guid}_{int}` as a segment request and routes it through the seal-and-wait path, so a file named `{key}_1.vtt` would be treated as a segment that never arrives.

## Copied video is cut at its own keyframes

When the video is encoded, `-force_key_frames` puts a keyframe every 4 seconds and the HLS muxer cuts there. When it is copied (a Remux, or a session that only converts the audio) a cut can only fall on a keyframe the file already has. The HLS muxer cuts at the first keyframe 4 seconds after the start of **that run**, so after a seek-restart the files no longer matched the playlist: a segment the playlist placed at 148–152 s could hold 140–150 s, and the player buffered the wrong stretch or stalled.

`SegmentPlan` fixes every cut before FFmpeg starts (`PlanSegments` in `FFmpegTranscodeService`):

- **Keyframes come from the file's own index**, not a decode: Matroska Cues found through the SeekHead (`MatroskaKeyframes`), or the MP4 sample tables, `stss` with `stts`/`ctts` and the edit list (`Mp4Keyframes`). `KeyframeIndex.TryRead` returns null for anything else and for a damaged file.
- **A cut is the first keyframe at least 4 s after the previous one** that has no other keyframe within 0.3 s before it or 0.4 s after it, so a small timestamp shift can't move a cut or a restart onto the neighbour. The playlist lists each segment with its own length; `TARGETDURATION` is the longest.
- **FFmpeg runs the segment muxer** (`-f segment -segment_times …`), which cuts exactly where it is told. Each cut time sits 0.15 s before its keyframe, because FFmpeg's timeline is the file's minus its start time (AAC priming, B-frame delay), and a cut placed exactly on the keyframe could miss it and cut at the next one.
- **A restart at segment n** seeks to 0.25 s past its keyframe with `-noaccurate_seek` (FFmpeg backs a seek off by 3/23 s when the video has B-frames, which still lands on the keyframe) and sets `-output_ts_offset` to the seek plus 1 s. Every run writes the same segments with the same timestamps, whatever segment it started from.
- **Even 4-second segments stay** for encoded video, an unknown duration, AVI / TS / other containers, a fragmented MP4, a first keyframe after 0.5 s, and keyframes too dense to cut between (median gap under 0.4 s). The log says which plan a session got.
- **Argument traps** (`PlaybackArguments`): the HLS muxer takes `-start_number`, not `-hls_start_number` (only the segment muxer has `-segment_start_number`); the wrong one exits with code 8, "Unrecognized option". After `-ss` FFmpeg restarts output timestamps at 0, so without `-output_ts_offset` segment 155 carries PTS 0-4 under a playlist slot at 620 s and the audio renderer gives up ("audio plays briefly, then dies after a seek"). An audio **Copy** is honoured only for AAC, MP3, AC-3 and E-AC-3: TrueHD and DTS-HD lose their extensions in MPEG-TS, and PCM, FLAC, Opus and Vorbis play badly over HLS, so anything else becomes AAC stereo (`HlsAudio.CanCopyToHls`). FLAC is the one exception, for a player that lists it in `hlsAudioCodecs` and only beside copied video cut at keyframes: FFmpeg silently drops FLAC from MPEG-TS, so the segment muxer writes those `{key}_{n}.ts` files as NUT (`PlaybackArguments.IntermediateFormat`; Matroska would round the timestamps to milliseconds), and each is rewrapped to fMP4 as `fLaC`. A session with no keyframe index converts it instead (`CopiesFragmentedMp4Audio` cleared after `PlanSegments`).

**Only finished segments are served.** The HLS muxer writes each segment under a temporary name (`-hls_flags temp_file`) and renames it when it is finished, so an encoded segment is served the moment its `.ts` exists (`IsSegmentSealed`). It used to wait 250 ms to see whether the file was still growing, which every first segment after a start or a seek paid. The segment muxer writes in place. So a copied segment is written as `{key}_{n}.part`, FFmpeg lists it in `_ffmpeg_{key}.list` once it is closed, and `PublishFinishedSegments` renames listed ones to `.ts`, replacing an earlier run's copy in one step. A copy session counts a segment as ready only when its `.ts` exists. A relaunch first publishes what the killed run finished, then deletes the list and the `.part` files left behind.

**MPEG-TS, not fMP4.** With fMP4 the timestamp offset lands in the edit list rather than the fragments, and with `-copyts` the first HEVC fragment after a restart came out 0.126 s late. TS restarts are exact, and hls.js plays HEVC from TS.

**The end of the stream.** The plan comes from the file's length, which is its longest track, so an audio or subtitle track running past the video gives a last planned segment with no video in it, and FFmpeg never writes one. The player asked for it until it gave up and sat on the last frame, with no Up Next and Skip Credits frozen too (issue #159). Now an even plan folds a final stretch under 0.5 s into the segment before it, as a keyframe plan already did. When an FFmpeg run exits cleanly at the end of the file, `FileEndsAfterSegment` records its last segment (the highest on disk, or the one before the run's start if it wrote none). A request past it is `SegmentAvailability.PastTheEnd`, which the segment route answers at once with **410 Gone** instead of relaunching FFmpeg. (A 404 already means "not yet", for the player's pre-seek probe.) The web player stops loading on a 410 and counts the item as finished (`usePlaybackFinished`, which also counts a stall within 6 s of the end), so Up Next takes over. A file with no stored length is measured with ffprobe (`SourceDuration`) before it is planned; the 4-hour placeholder is left only for a file ffprobe can't read.

The seek-restart rules count **seconds, not segments**, because copied segments vary in length: a request within 4 minutes of where the current run started waits for it, and a request more than 20 s behind it is a real seek once something has been served.

Tests: `SegmentPlanTests`, `KeyframeReaderTests` (built EBML and MP4 boxes), `KeyframeSegmentArgumentTests` (pinned FFmpeg arguments), `SegmentPublishingTests`, and `KeyframeSegmentFileTests`, which runs real FFmpeg on H.264 and HEVC in MKV and MP4 with uneven keyframes: the index must match ffprobe, every segment must start on its planned keyframe, and two restarts must write the same segments as a whole run. It is skipped without ffmpeg and ffprobe on PATH.

## HEVC to Apple players is fragmented MP4

Apple's players decode HEVC from HLS only inside fragmented MP4 (HLS Authoring Specification, rule 1.5): given HEVC in MPEG-TS, AVPlayer reports ready, plays the audio and draws no picture (measured on a Main10 clip: 0 frames in TS, full size in fMP4). `HlsSegmentFormat.UsesFragmentedMp4` sends fMP4 when the session's device type is `iPhone`, `iPad`, `Mac` or `Apple TV` and the output video is HEVC, copied or encoded; everything else, H.264 to Apple players included, stays MPEG-TS. Live TV is MPEG-TS only, so `HlsSegmentFormat.LiveLimits` takes HEVC out of what an Apple player is offered there, and an HEVC channel is encoded to H.264. Copied FLAC goes out as fMP4 on every device (`HlsSegmentFormat.CarriesFragmentedMp4Audio`), and the rewrap marks the video `hvc1` only when it is HEVC. Dolby Vision video copied into HLS for a player that sends `hlsDolbyVision` goes out as fMP4 too, whatever the device, with the Dolby Vision configuration put into its init segment and a master playlist naming it (`docs/dolby-vision.md`, Dolby Vision over HLS); for any other player a profile 8 copy plays as its HDR10 base, and profile 5 is converted. The same players refuse HEVC that an MP4 marks `hev1` (or `dvhe`), the sample entry that keeps its parameter sets in the stream, with AVFoundation error -11828 (seen on a Mac on a backdrop trailer), and play it once marked `hvc1`. Each video track stores the mark ffprobe reads as `codec_tag_string` (`MediaVideoTrack.CodecTag`, `SampleEntryTag`; an empty string for none, as in MKV; null only before it was read), and `HevcSampleEntry.AppleRefuses` makes such a file a `Remux` for an Apple player: video and audio copied into HLS, so the fMP4 path above relabels it `hvc1`, with no encode, and a backdrop trailer preview, which refuses only a transcode, still plays. Other players, MKV files and files marked `hvc1` are unchanged.

The transcoder still writes `.ts`; segmenting, seeking, throttling and workers are untouched. `PlaybackDecisionVM.FragmentedMp4` makes the playlist version 7 with `#EXT-X-MAP:URI="<id>_init.mp4"` and `<id>_<n>.m4s` entries, and `FragmentedMp4Segments.EnsureAsync` cuts each `.m4s` from its finished `.ts` on request with an ffmpeg stream copy: `-copyts`, `movflags=+frag_discont`, `use_editlist=0` and `avoid_negative_ts=disabled` write each segment's own decode times and no edit list, so every frame plays at its `.ts` time whichever segment the init came from (with an edit list, each segment was timed by its first frame's reorder delay, which is longer where an open-GOP keyframe has leading pictures, and the stream's one init put every later segment 0.167 s behind its sound); `-tag:v hvc1`, which ffmpeg drops for H.264 when an HDR transcode fell back to it; `aac_adtstoasc` for AAC, found with ffprobe, which lists a TS stream twice (once under its program), hence `FirstLine`. `EnsureInitAsync` makes the init segment from the lowest-numbered `.ts` on disk. Inits cut from different segments differ only in the AAC bitrate fields, so one serves the whole stream, segments before a resume point included. The `.m4s` copies stay beside the `.ts` until the stream ends (`StopProcessAndCleanFilesAsync`), so an Apple HEVC stream takes about twice the transcode folder's space.

## Throttling

A transcode stops working ahead of the viewer once it has a buffer written. `TranscodeThrottleWorker` calls `ITranscodeService.ThrottleAsync` every 5 seconds. For each encoding session it measures how far the last finished segment runs past the one the player last fetched (`LastServedSegment`, set by `NotifySegmentServed`), and `TranscodeThrottle.Decide` says what to do:

- **Pause** at `TranscoderThrottleBuffer` seconds ahead (Settings → Playback → Convert ahead by, default 60, never under 30). FFmpeg pauses on `p` written to its stdin and resumes on `u` (`LocalTranscodeRun.SetPausedAsync`). Only jellyfin-ffmpeg understands them; the Docker image ships it (`HostEnvironmentDetector.HasJellyfinFfmpeg`), and without it nothing pauses.
- **Resume** when the player is within half the buffer of the edge, so it doesn't flap at the line, and at once when the player asks for a segment that isn't written yet (`EnsureSegmentAvailableAsync`), whether it caught up or seeked.
- **Leave alone** copied video (cheap to run to the end), a setting of 0, and a session the player hasn't fetched from yet.

A paused FFmpeg keeps its process and decoder state, so resuming costs nothing, and idle eviction still stops it like any other session. Segments are written under a temporary name (`-hls_flags temp_file`) and renamed when finished, so a paused run never leaves a half-written `.ts` for the seal check to take as finished. Every pause and resume is logged with its reason.

Plex throttles this way by default. Jellyfin has the same pause and resume but leaves it off, with a 60-second minimum.

Tests: `TranscodeThrottleTests` (the decision) and `TranscodeThrottlingFileTests`, which runs real jellyfin-ffmpeg: a transcode far ahead pauses and writes nothing, then carries on once the player catches up. It is skipped without jellyfin-ffmpeg on PATH; the PR check installs jellyfin-ffmpeg7, so it runs there.

## Watch state

A progress ping (`PUT /api/streaming/sessions/{id}/ping`) is taken only from the account that started the stream, as the stats and subtitle routes are: another account's ping answers 404, the same as for a stream that doesn't exist, and `DELETE /api/streaming/sessions/{id}` from another account does nothing (204). How a ping brings back a stream the 5-minute sweep ended is in `docs/public-api.md` (playback events). A progress ping writes `UserMediaState` through `StreamRepository.UpdateUserMediaStateAsync`, and `WatchStateTransition` decides what it means:

- past **90%** → played, resume cleared to 0
- a re-watch that gets **30 seconds** in → **not** played any more, resume where the viewer is
- before **30 seconds** (`MinimumResumeSeconds`) → no resume point, so a peek gives no Resume button or Continue Watching tile
- anything else → left as it was

`IsPlayed` used to be `IsPlayed || completed`, so it could only ever go true. Re-watching a finished item stored a resume position nothing surfaced, because all three consumers require it to be false: the details page (`inProgress = resumePos > 0 && !isPlayed`), the watched check, and the Continue Watching query (`ResumePositionSeconds > 0 && !s.IsPlayed`). The only escape was marking it unwatched by hand.

The 30-second window (`RestartGraceSeconds`, equal to the minimum resume) exists because a ping can land at position 0 before the player has seeked to its resume point — clearing on that would wipe a finished item's state for someone who never restarted it. An unknown duration (Live TV) leaves the flag alone entirely.

## Watch history

Admin → Watch History (`GET /api/streaming/admin/history`, `StreamHistoryProjection`) lists stream sessions grouped by profile, device and title for each **local day** in the server time zone (`ScheduleClock`, `AT TIME ZONE` in SQL). Grouping by UTC day used to fold an evening's watch into the next morning's sessions for anyone west of Greenwich, and gave the row the newest session's date with the oldest session's time.

**A trailer or other extra is never a play.** `POST /api/streaming/start-extra` starts an extra (`StreamSession.ExtraId` set), and its session is deleted when it stops, when the device starts anything else and when it dies unpinged (`EndDeadSessionsAsync`), so it never reaches Watch History, a profile's play history or Most Watched, and a ping on one writes no watch state. While it plays, Now Playing and the dashboard leave it out (`NowPlayingSessionDto.IsExtra`); it still counts against the remote bandwidth limits. The extras row's player sends the plain request, which ends whatever else the device was playing. A title page's backdrop trailer sends `preview: true` (`StartExtraPreviewAsync`): it ends only another preview on the device, never a title, and is refused with **204 No Content** when the trailer would need a transcode (Direct Play and remux go ahead), so the page keeps its image. Starting a title deletes the device's preview. Which trailer a title plays is its first trailer extra by title (the details page's `extras` order); Home row items carry it as `trailerId` (`LibraryItemVM` through `TitleTrailer.Id`, and `ContinueWatchingVM`), a season its own else its show's, and an episode its season's else its show's (local extras in a season folder belong to the season), which the TV apps' Home heroes play the same way.

**Removing plays.** A row's menu (right click or a long press on the web, holding OK on a TV, Options on Roku) and its trash button delete plays from the history, after a confirmation. A grouped row sends every sitting in it, an opened sitting only itself. All three routes take `{ "ids": [...] }` (1 to 1000) and answer `{ removed, stillPlaying }`:

| Route | Who, and which plays |
| --- | --- |
| `POST /api/streaming/admin/history/remove` | A server admin, anyone's |
| `POST /api/users/{userId}/play-history/remove` | A server admin, any of the account's plays; any other profile, only its own. A child's profile gets a 403 |
| `POST /api/admin/music/history/remove` | A server admin, anyone's music plays (`TrackPlayHistory`) |

`GET /api/users/{userId}/play-history` answers `canRemove` by the same rule (`AuthExtensions.CanRemoveHistory`), and every client leaves the option out when it is `false`. A server from before the field sends nothing, which reads as allowed. A profile carries no child flag, so a rating limit (an allowed list for movies, TV or music, or unrated titles blocked) is what counts as a child's; a limit on libraries alone doesn't.

Only the play record goes, so it stops counting in Most Watched and Popular. `UserMediaState` is not touched: watched marks, resume points and Continue Watching stay. Ids that belong to someone else are skipped without saying so, and a session that has not ended is kept and counted in `stillPlaying`, because its pings would otherwise write to a deleted row. The web refetches the page and steps back one when it empties.

- **Everything filters on the server, then pages.** `profileId`, `libraryIds` and `streams` (`DirectPlay`, `DirectStream`, `Transcode`; comma-separated) narrow the sessions before grouping. Groups are ordered by their most recent session, with ties broken by item, profile and device so a row can't move between pages, and `total` counts groups. The page used to load page 1 only and filter those rows in the browser.
- **Profile, then account.** A row names the profile that watched and, when the two differ, the account beneath it. A profile keeps the name it was created with when the account is renamed. `profileId` filters on the server; the dropdown lists every profile from `GET /api/users`, grouped by account.
- **Title.** An episode row leads with the show; the episode number and title sit beneath it (`S02E01 · Ooze`).
- **IP and location** are the stream's own: `StreamSession.IpAddress` / `Location`, written when the stream starts. `StreamingEndpoints` passes `HttpContext.GetClientAddress()` to `StreamManager`, because the device row is only refreshed every five minutes and can still hold the previous network. The location is the device's when the address matches the device's last one, and otherwise comes from `IClientLocationResolver` (the same lookup `DeviceTrackingMiddleware` uses; a public address is remembered for 12 hours). The same address decides whether the stream counts as remote for the bandwidth limits. A session started before these columns existed has neither, and shows the device's current address and location (`ClientDevice.LastIpAddress` / `Location`) as it did before; a session with an address but no location shows no location, not the device's. Now Playing reads the same fields.
- **Duration** is time played: elapsed time minus paused time (`WatchProgress.WatchedSeconds`).
- **Status** (`WatchProgress.PercentComplete`) trusts where a session stopped only when at least half of the stretch it moved across was actually played; otherwise only the minutes played count, from where it started. Skipping an intro or the credits still finishes a title, while jumping to the end in thirty seconds doesn't. A grouped row shows the furthest any of its sessions got. The length is the played part's (`MediaPartId`), falling back to the item's analysis.

## Playback info

The player's info button opens **Playback info**: how this stream is playing, then the playing file (the same `MediaInfoDialog` as the details page, given a `title` and a `lead`).

- **The server's side:** `GET /api/streaming/sessions/{id}/stats` (`PlaybackStatsManager` → `PlaybackStats.Build`; only the account that started the stream). The panel asks every 2 seconds while open.
  - **Source:** container and bitrate, then the video's codec, profile, level, bit depth, HDR, size, frame rate and bitrate, and the audio's language, codec profile (`DTS-HD MA`), channels and layout, sample rate and bitrate.
    - Level, audio profile, sample rate and stream bitrates aren't stored, so `IMediaAnalyzerService.ReadStreamFactsAsync` probes the file the first time it's asked. `StreamFactsCache` keeps 64 files for 30 minutes.
  - **Output:** each stream's strategy, the output codec, size and HDR from the session, and from the transcoder the target and peak bitrate, tone mapping, encoder and decoder.
  - **Transcoder:** `ITranscodeService.GetStatus` reads it from the FFmpeg command that was launched (`TranscodeSummary`), so it can't disagree with what runs. FFmpeg's progress lines (`fps=… speed=…x`, `TranscodeProgress`) give the live frame rate and speed, and stay out of the stderr kept for error reports. It also says when the transcode has finished the file, is paused by throttling (so its last speed isn't shown as current), or moved to the CPU after a GPU error.
- **Why:** `/streaming/start` returns the decision's `reasons` (`StreamDecisionDto.Reasons`, the sentences the joined `Reason` is made of), and the player keeps them on `currentMedia`.
- **The player's side**, read each second: hls.js, native HLS or the file; hls.js's bandwidth estimate; seconds buffered ahead; dropped frames (`getVideoPlaybackQuality`); and a text subtitle the player draws itself.

The wording is in `utils/playbackStats.ts`. Tests: `PlaybackStatsTests`, `TranscodeSummaryTests` (against real built arguments), `StreamFactsReadingTests`, `playbackStats.test.ts`, `PlaybackStatsSections.test.tsx`.

## Reading the log for a playback report

A report of "plays but no picture" or "audio drops out" from a device you do not have can be read from the server log. Three lines, in order, for one play:

1. `Stream decision for <media id>: …` (`StreamManager`, `StreamDecisionLog`): the client's device type, what it claimed (video, **hlsVideo**, audio, containers, bit depth, channels, HDR), the source (container, video codec and size, bit depth, HDR, audio), what was chosen (strategy, `Copy`/`Transcode` and the target codec and container) and the reasons. `hlsVideo=[…](default for this device type)` means the client reported no HLS codec list and `HlsVideoCarriage` filled one in. A device that lists `hevc` there gets HEVC copied into MPEG-TS segments.
2. `FFmpeg transcode launched for <media id> …: <command>`: the exact FFmpeg command.
3. `Segment <n> of <media id> as the player receives it: …` (`SegmentProbe`): ffprobe of the first segment written, so the codec, its tag, profile, level, pixel format, size (and the coded size when it differs) and `audio starts +0.020s from the video`. It is logged a moment after the start and never delays playback; no ffprobe, no line.

None of the three names a file path, address, account or token.

## Gotchas

- **Concurrent sessions on the same title share a transcode.** `_activeTranscodes` is keyed by media item id, so two clients playing the same movie collide on the video. Subtitles are not affected — the cache is keyed on (part, track), so two viewers with different subtitle choices get different files.
- **The subtitle route needs the auth header**, so a client can't point a `<track src>` or a native player's URL loader straight at it. Fetch it through the normal API client and hand the player the bytes (on web, a blob URL).
- **A first request can take as long as the extraction.** That is the trade for never blocking `/start`; it costs once per (part, track), and the client owns the request so it can show its own pending state.
- **Token scope and temp-dir defaults live on `StreamManager`** (`PlayTokenScope`, `HlsTokenScope`, `HlsTokenTtl`, `DefaultTranscodeTempDirectory`) and `StreamingEndpoints` references them. They were duplicated literals; a silent drift 404s every subtitle.
