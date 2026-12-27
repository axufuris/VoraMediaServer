# Dolby Vision profiles

A Dolby Vision file is one of several profiles, and a player that shows Dolby Vision does not play every profile. Vora reads the profile of each file and the profiles each player's decoder plays, and shows Dolby Vision only where both agree. Everywhere else the viewer gets the picture the file carries underneath (HDR10 or HLG), or a tone-mapped one when there is none.

## The profiles that matter

| Profile | Where it comes from | Picture underneath | `HdrType` |
| --- | --- | --- | --- |
| 5 | streaming services, WEB-DLs | none (IPT-PQ-c2 colour, wrong without Dolby Vision) | `DoVi` |
| 7 | UHD Blu-ray, remuxes | HDR10, plus an enhancement layer | `DoVi/HDR10` |
| 8.1 | hybrids, WEB-DLs | HDR10 | `DoVi/HDR10` (or `DoVi/HDR10Plus`) |
| 8.4 | phones, some streams | HLG | `DoVi/HLG` |

Profiles 7 and 8.1 have the same `HdrType`, because the label only says what a screen without Dolby Vision gets. The profile number is a separate field, so every client that reads `HdrType` today reads it exactly as before.

Streaming boxes with Dolby Vision (Apple TV, Fire TV, Shield, Roku, Chromecast) play 5 and 8, and not 7. On those, a profile 7 file shows its HDR10 picture: the player ignores the enhancement layer and the metadata it cannot use.

## What the server stores

- `MediaVideoTracks.DolbyVisionProfile` (`int?`): the `dv_profile` of the stream's `DOVI configuration record`, read by `HdrClassifier.DolbyVisionProfile` on every scan. It is set only for a track labelled Dolby Vision, so profile 8.2 (an SDR picture underneath, labelled SDR) stores nothing.
- Tracks scanned before the field existed are probed on their first play, with the width and height (`VideoTrackGeometryFill`: a Dolby Vision track with no profile counts as missing).
- `ClientDevices.DolbyVisionProfiles` (`int[]`, nullable): what the player's decoder plays, from the device capability report (`DeviceCapabilitiesDto.DolbyVisionProfiles`) and from each play request (`DeviceCapsDto.DolbyVisionProfiles`).
- The migration is folded into `ChangesSinceInitial` (`docs/database.md`).

The title details (`MediaDetailsPartVideoTrackVM`), the stream info the decision reads (`TrackStreamInfoDto`), Playback info (`PlaybackVideoStatsVM`) and the stream decision log line all carry the profile.

## What a client reports

`supportedHdrFormats` is the **screen**: `DolbyVision` there means the display shows it. `dolbyVisionProfiles` is the **decoder**. They are separate fields for the same reason a detected audio output and a viewer's pick are: folding them together made one fact impossible to express.

- **No list, or an empty one** (every app released before this field): the server takes `[5, 8]` (`DolbyVisionDelivery.AssumedDecoderProfiles`), which every Dolby Vision device plays.
- **Web**: `MediaSource.isTypeSupported` for `dvh1.05.06`, `dvhe.07.06` and `dvh1.08.06` (`detectDolbyVisionProfiles` in `utils/hardwareScanner.ts`).
- **Vora Desktop (mpv)**: `[5, 7, 8]` (`DESKTOP_DOLBY_VISION_PROFILES`). mpv applies the metadata of 5 and 8, and of 7 to its base layer (it has no enhancement layer decoder, so a full enhancement layer is left out, as in the 8.1 rewrite), so Desktop plays a profile 7 file as it is and is never remuxed for the rewrite.
- **Android and Android TV**: the `video/dolby-vision` decoder's profile levels from `MediaCodecList`.
- **Apple TV and iOS**: Apple lists no profiles; the app sends the ones Apple supports, 5 and 8, when Dolby Vision is an available HDR mode.
- **Roku**: the profiles its `CanDecodeVideo` accepts.

`hlsDolbyVision` (on each play request, `DeviceCapsDto.HlsDolbyVision`, never stored) says the player shows Dolby Vision from an HLS stream of fragmented MP4 whose init segment carries the Dolby Vision configuration. Leaving it out, as every app released before it does, keeps Dolby Vision to the file itself. Vora Desktop sends it, since mpv reads the record from the init segment as it does from the file; the web app never does, because no browser's Media Source shows Dolby Vision.

The clients' own direct-play checks (badges, the quality panel, track chips) follow the same rule: `decodesDolbyVision` in `utils/playbackDecision.ts` on the web.

## The decision

In `BestPathDecisionManager`, for the chosen video track:

1. `RenderableHdrFormats(HdrType)` lists what the file can show: Dolby Vision plus the picture underneath.
2. Dolby Vision is struck from that list when the client's decoder does not play the file's profile (`DolbyVisionDelivery.Decodes`; an unknown profile counts as 5 for `DoVi`, 8 otherwise). A profile 7 file on a Dolby Vision box that does not play 7 is then an HDR10 file: it plays as it is on an HDR10 screen, unless it is rewritten as 8.1 (step 4).
3. **Dolby Vision reaches the screen from the file itself, or from HEVC copied into HLS for a player that sends `hlsDolbyVision`** (`dolbyVisionInHls`: the screen shows Dolby Vision and the decoder plays the profile). Such a stream goes out as Dolby Vision fragmented MP4 (below), and its reasons say "Dolby Vision: Kept in the HLS stream". For any other player a stream copied into HLS shows the picture underneath, because MPEG-TS carries no Dolby Vision signalling and a decoder takes it for plain HEVC.
4. **Profile 5 is copied into HLS only for a player that keeps Dolby Vision there.** With no picture underneath it would play in the wrong colours, so for every other player, where the stream has to be HLS (a remux, or audio that needs converting), the video is converted and tone-mapped (`dolbyVisionLostInHls`, reason "Dolby Vision with no HDR10 or HLG picture underneath only plays from the original file, and the stream has to be HLS"). It counts like video re-encoded for an HLS player that cannot take the codec: the same penalty, so a track that avoids it wins.
5. **Profile 7 is rewritten as 8.1 for a player that decodes 8 and not 7** (`DolbyVisionDelivery.DecodesOnlyAsProfileEight`), when the player sends `hlsDolbyVision`, its screen shows Dolby Vision and the server converts (`convertsDolbyVisionProfile7`: the **Convert Dolby Vision profile 7 to 8.1** switch, `ServerSettings.ConvertDolbyVisionProfile7`, on by default, and `dovi_tool` answering `--version`; `StreamManager` asks once). Dolby Vision then stays on the list for HLS only: a stream that is HLS anyway keeps it as 8.1, and a file that would have played as it is (as HDR10) is remuxed instead (`remuxesForDolbyVision`, reason "Remux: This player shows Dolby Vision profile 7 only as profile 8.1 …"), except when the audio would have to be converted for HLS (TrueHD, DTS: lossless audio is not given up for Dolby Vision), when the player draws an image subtitle from the file, or under the **Direct** profile, which plays the file. Both carry the reason "Dolby Vision: Profile 7 is rewritten as profile 8.1 in the HLS stream …".
6. `OutputHdrType` is what reaches the screen (`DolbyVisionDelivery.Delivered`): the full label on a Direct Play that shows Dolby Vision (never a profile 7 file that only shows as 8.1) or on video copied into Dolby Vision HLS, otherwise the picture underneath (`DoVi/HDR10` becomes `HDR10`). Playback info, Now Playing and the history show that.

A client that reports no HDR formats at all is not judged on HDR, as before.

The decision matrix (`tests/Vora.Application.Tests/Streaming/Matrix/`) pins this with profile 5, 7 and 8 files, a Roku that reports `[5, 8]`, an Android TV whose decoder plays `[5, 7, 8]`, and an Apple TV and an Android TV that send `hlsDolbyVision`:

- Dolby Vision reaches the screen only from the file's own video, played as it is or copied into HLS for a player that takes it there, on a screen that shows it, through a decoder that plays the file's profile.
- A file played as it is says Dolby Vision when the screen and the decoder show it.
- Video copied into HLS for a player that takes Dolby Vision there says Dolby Vision when the screen and the decoder show it.
- Dolby Vision that cannot be shown plays the HDR10 picture underneath when the video is not converted.
- Dolby Vision with no HDR10 picture underneath is copied into an HLS stream only for a player that takes Dolby Vision there and shows it.
- Profile 7 on a player that shows Dolby Vision only as 8.1 is rewritten as 8.1 in HLS, not played from the file as HDR10, when its audio goes into HLS as it is, except under Direct. The situation "Dolby Vision profile 7 to 8.1 turned off" runs every profile 7 title with the switch off.

## Dolby Vision over HLS

A stream whose decision copies Dolby Vision video into HLS (`HlsSegmentFormat.KeepsDolbyVision`: video copied, `OutputHdrType` Dolby Vision) is served as fragmented MP4 to every player, not only Apple's (`HlsSegmentFormat.UsesFragmentedMp4`). Nothing else in the pipeline changes: the copied video is still cut into MPEG-TS at the file's keyframes, and each `.m4s` is packaged from its `.ts` on request (`FragmentedMp4Segments`, `docs/streaming.md`).

- **What MPEG-TS keeps.** The per-frame Dolby Vision metadata (the RPU NAL units) is part of the HEVC stream and survives the copy into MPEG-TS and the repackaging. The stream-level **Dolby Vision configuration record** does not: MPEG-TS has nowhere to put it, so the init segment FFmpeg writes is plain `hvc1`, and `-strict unofficial` cannot bring it back.
- **The record.** At the start of the transcode the server probes the source's record (`HdrClassifier.ProbeAsync` → `DolbyVisionConfiguration`: profile, level, the picture underneath, which layers are present) into `PlaybackDecisionVM.DolbyVision`; `ITranscodeService.PackagingOf` hands it to the packaging.
- **The init segment.** `FragmentedMp4Init.WithDolbyVision` puts the 24-byte record into the HEVC sample entry as `dvcC` (profile 7 and below), `dvvC` (8 to 10) or `dvwC`, and grows every box around it. It is byte for byte the box FFmpeg writes when it muxes the source straight to MP4 with `-strict unofficial`. A profile with a compatible picture underneath (8.1, 8.2, 8.4) keeps the `hvc1` sample entry, so a decoder without Dolby Vision plays the base layer; profile 5 becomes `dvh1`.
- **No master playlist for a compatible profile.** A profile with a compatible picture underneath (8.1, 8.2, 8.4, and profile 7 rewritten as 8.1) is served as the media playlist itself, through the ordinary redirect: its init segment's `dvvC` is what AVFoundation reads to show Dolby Vision, and the base layer plays as HDR10, HLG or SDR without it. A master playlist that named the base as `hvc1` with `SUPPLEMENTAL-CODECS` made AVPlayer spin forever (iPhone 13, iOS 18.7, 2026-12-27) while the very same media playlist with no master played at once; Apple's own Dolby Vision HLS samples name the codec `dvh1…` directly, the profile-5 form, not the compatible-base form.
- **The master playlist, for profile 5 only.** Profile 5 has no picture underneath, so a player without Dolby Vision must not be handed it as plain HEVC; `/play` answers it with the master playlist itself (`HlsMasterPlaylist.ForDolbyVisionAsync`, which returns null for a compatible base), never a redirect: AVPlayer follows a 302 for its first load but asks `/play` again for a master playlist, and failed with *unsupported URL (-1002)* when that answer was a redirect with a relative `Location`. Its one `EXT-X-STREAM-INF` names the media playlist by absolute path (`/api/streaming/hls/s/{token}/{id}.m3u8`), which resolves against whatever scheme and host the player used, so nothing behind a reverse proxy has to know them, and carries `CODECS` (`dvh1.05.06`, naming Dolby Vision directly, plus the audio's `ec-3` / `ac-3` / `mp4a.40.2` / `fLaC`), `RESOLUTION` and `VIDEO-RANGE=PQ`. Audio with no HLS codec name sends the media playlist instead. Nothing is written to disk for the master.
- **Seeks.** The init segment is cut once, from the first segment written, and patched once, so a seek-restart serves the same one.

Verified with the server image's FFmpeg (7.1.4-Jellyfin) on profile 8.1 remuxes: 5 of 5 frames keep their RPU through MPEG-TS, the patched init segment reads back as `DOVI configuration record` profile 8 / level 6 / compatibility 1, and the stream decodes (`FragmentedMp4SegmentsTests`, `FragmentedMp4InitTests`).

## Profile 7 to 8.1

Blu-ray rips carry profile 7: an HDR10 base layer, an enhancement layer (FEL or MEL) as NAL units of type 63, and the metadata (RPU) as type 62 with profile 7's mapping. Boxes that play 8 show it as HDR10. Rewriting the RPUs as 8.1 and dropping the enhancement layer gives them Dolby Vision, over Dolby Vision HLS (above); nothing is re-encoded.

- **The tool.** `dovi_tool` (MIT, quietvoid), pinned to 2.3.4 by version and SHA-256: the Docker image installs the static musl build for amd64 and arm64 into `/usr/local/bin` (`src/Vora.Api/Dockerfile`, step 3b, its licence in `/usr/share/doc/dovi_tool`), the Windows bundle puts `dovi_tool.exe` in `tools\` (`installer/windows/dependencies.json`, `build-bundle.ps1`, `test-bundle.ps1`, `update-dependencies.ps1`, the licence from `installer/windows/notices/`), and `ToolPaths.DoviTool` finds it. The PR checks install the same build, so the conversion tests run against the image's FFmpeg. The FFmpeg in the image cannot do this: its `dovi_rpu` filter only strips or compresses the metadata, and `hevc_metadata=remove_dovi=1` strips the layer and the metadata together.
- **Per segment, in place.** `FFmpegTranscodeService` turns `PlaybackDecisionVM.ConvertsDolbyVisionProfile7` on when Dolby Vision is kept in HLS, the source's record says profile 7 and the switch is on; `FragmentedMp4Packaging.Of` then marks the packaging `ConvertsProfileSeven` with the record as delivered (`ProfileSevenConversion.Delivered`: profile 8, compatibility 1, no enhancement layer, so the init segment gets `dvvC` and, as a compatible base, the stream goes out as the media playlist with no master). After FFmpeg repackages a `.ts` as fMP4, `ProfileSevenConversion.ConvertAsync` reads the video samples of the `.m4s` (`FragmentedMp4Samples`: every `moof`'s `trun` runs, `default-base-is-moof`), takes each frame's RPU (`DolbyVisionRpus`), writes them in decode order to an RPU file, runs `dovi_tool editor` with `{"mode":2}` (mode 2 is `dovi_tool -m 2 convert --discard`'s conversion, byte for byte, and keeps the order, where `extract-rpu` puts RPUs in display order), and writes each frame back without its type 63 units and with the converted RPU where the old one was, fixing every sample size, every `trun` data offset and the `mdat` size. The timing boxes are untouched, so every frame keeps its time, and the audio samples are copied byte for byte.
- **When it fails.** A dovi_tool error, a timeout (30 s) or a different count of RPUs logs a warning and the segment goes out without RPUs or enhancement layer, so it plays its HDR10 picture; a segment whose boxes cannot be read is not served.
- **What it loses.** A disc with a full enhancement layer (FEL) loses the detail the layer carried and the mapping is reset (mode 2, as Plex and Jellyfin users do it); a few such discs look worse than their HDR10 picture, which is what the switch (System Settings → Core → Transcoding) is for.
- **Tests.** `ProfileSevenConversionTests` run everywhere on fixtures cut from a profile 7 FEL stream (x265 base and enhancement layers with dovi_tool's `fel_orig.bin` RPU, muxed by `dovi_tool mux` and `mkvmerge`, cut and repackaged the way the server does): writing `dovi_tool -m 2 convert --discard`'s RPUs back gives its frames NAL for NAL, the AAC samples come through unchanged, and too few RPUs leave the segment alone. `FragmentedMp4SegmentsTests` runs the real path where FFmpeg and dovi_tool are installed (profile 8, compatibility 1, no enhancement layer, 12 RPUs, decodes, the times of the `.ts`). `ProfileSevenDecisionTests` pins the decision; the matrix rules are above.
