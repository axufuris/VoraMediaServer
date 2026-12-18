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
- **Vora Desktop (mpv)**: `[5, 8]` (`DESKTOP_DOLBY_VISION_PROFILES`). mpv applies the metadata of 5 and 8; it has no enhancement layer decoder for 7.
- **Android and Android TV**: the `video/dolby-vision` decoder's profile levels from `MediaCodecList`.
- **Apple TV and iOS**: Apple lists no profiles; the app sends the ones Apple supports, 5 and 8, when Dolby Vision is an available HDR mode.
- **Roku**: the profiles its `CanDecodeVideo` accepts.

`hlsDolbyVision` (on each play request, `DeviceCapsDto.HlsDolbyVision`, never stored) says the player shows Dolby Vision from an HLS stream of fragmented MP4 whose init segment carries the Dolby Vision configuration. Leaving it out, as every app released before it does, keeps Dolby Vision to the file itself. Vora Desktop sends it, since mpv reads the record from the init segment as it does from the file; the web app never does, because no browser's Media Source shows Dolby Vision.

The clients' own direct-play checks (badges, the quality panel, track chips) follow the same rule: `decodesDolbyVision` in `utils/playbackDecision.ts` on the web.

## The decision

In `BestPathDecisionManager`, for the chosen video track:

1. `RenderableHdrFormats(HdrType)` lists what the file can show: Dolby Vision plus the picture underneath.
2. Dolby Vision is struck from that list when the client's decoder does not play the file's profile (`DolbyVisionDelivery.Decodes`; an unknown profile counts as 5 for `DoVi`, 8 otherwise). A profile 7 file on a Dolby Vision box that does not play 7 is then an HDR10 file: it plays as it is on an HDR10 screen.
3. **Dolby Vision reaches the screen from the file itself, or from HEVC copied into HLS for a player that sends `hlsDolbyVision`** (`dolbyVisionInHls`: the screen shows Dolby Vision and the decoder plays the profile). Such a stream goes out as Dolby Vision fragmented MP4 (below), and its reasons say "Dolby Vision: Kept in the HLS stream". For any other player a stream copied into HLS shows the picture underneath, because MPEG-TS carries no Dolby Vision signalling and a decoder takes it for plain HEVC.
4. **Profile 5 is copied into HLS only for a player that keeps Dolby Vision there.** With no picture underneath it would play in the wrong colours, so for every other player, where the stream has to be HLS (a remux, or audio that needs converting), the video is converted and tone-mapped (`dolbyVisionLostInHls`, reason "Dolby Vision with no HDR10 or HLG picture underneath only plays from the original file, and the stream has to be HLS"). It counts like video re-encoded for an HLS player that cannot take the codec: the same penalty, so a track that avoids it wins.
5. `OutputHdrType` is what reaches the screen (`DolbyVisionDelivery.Delivered`): the full label on a Direct Play that shows Dolby Vision or on video copied into Dolby Vision HLS, otherwise the picture underneath (`DoVi/HDR10` becomes `HDR10`). Playback info, Now Playing and the history show that.

A client that reports no HDR formats at all is not judged on HDR, as before.

The decision matrix (`tests/Vora.Application.Tests/Streaming/Matrix/`) pins this with profile 5, 7 and 8 files, a Roku that reports `[5, 8]`, an Android TV whose decoder plays `[5, 7, 8]`, and an Apple TV and an Android TV that send `hlsDolbyVision`:

- Dolby Vision reaches the screen only from the file's own video, played as it is or copied into HLS for a player that takes it there, on a screen that shows it, through a decoder that plays the file's profile.
- A file played as it is says Dolby Vision when the screen and the decoder show it.
- Video copied into HLS for a player that takes Dolby Vision there says Dolby Vision when the screen and the decoder show it.
- Dolby Vision that cannot be shown plays the HDR10 picture underneath when the video is not converted.
- Dolby Vision with no HDR10 picture underneath is copied into an HLS stream only for a player that takes Dolby Vision there and shows it.

## Dolby Vision over HLS

A stream whose decision copies Dolby Vision video into HLS (`HlsSegmentFormat.KeepsDolbyVision`: video copied, `OutputHdrType` Dolby Vision) is served as fragmented MP4 to every player, not only Apple's (`HlsSegmentFormat.UsesFragmentedMp4`). Nothing else in the pipeline changes: the copied video is still cut into MPEG-TS at the file's keyframes, and each `.m4s` is packaged from its `.ts` on request (`FragmentedMp4Segments`, `docs/streaming.md`).

- **What MPEG-TS keeps.** The per-frame Dolby Vision metadata (the RPU NAL units) is part of the HEVC stream and survives the copy into MPEG-TS and the repackaging. The stream-level **Dolby Vision configuration record** does not: MPEG-TS has nowhere to put it, so the init segment FFmpeg writes is plain `hvc1`, and `-strict unofficial` cannot bring it back.
- **The record.** At the start of the transcode the server probes the source's record (`HdrClassifier.ProbeAsync` → `DolbyVisionConfiguration`: profile, level, the picture underneath, which layers are present) into `PlaybackDecisionVM.DolbyVision`; `ITranscodeService.PackagingOf` hands it to the packaging.
- **The init segment.** `FragmentedMp4Init.WithDolbyVision` puts the 24-byte record into the HEVC sample entry as `dvcC` (profile 7 and below), `dvvC` (8 to 10) or `dvwC`, and grows every box around it. It is byte for byte the box FFmpeg writes when it muxes the source straight to MP4 with `-strict unofficial`. A profile with a compatible picture underneath (8.1, 8.2, 8.4) keeps the `hvc1` sample entry, so a decoder without Dolby Vision plays the base layer; profile 5 becomes `dvh1`.
- **The master playlist.** `/play` redirects such a stream to `{id}_master.m3u8` (`HlsMasterPlaylist`), one `EXT-X-STREAM-INF` for the media playlist with `CODECS` (the HEVC codec read from the init segment's `hvcC`, e.g. `hvc1.2.4.L153.B0`, or `dvh1.05.06` for profile 5, and the audio's `ec-3` / `ac-3` / `mp4a.40.2` / `fLaC`), `SUPPLEMENTAL-CODECS="dvh1.08.06/db1p"` (`db4h` over HLG, `db2g` over SDR) for a compatible profile, `RESOLUTION` and `VIDEO-RANGE` (PQ, HLG or SDR), which Apple TV uses to switch the TV's mode. Audio with no HLS codec name sends the media playlist instead, as before. The file is named under the stream's prefix and removed with its segments.
- **Seeks.** The init segment is cut once, from the first segment written, and patched once, so a seek-restart serves the same one.

Verified with the server image's FFmpeg (7.1.4-Jellyfin) on profile 8.1 remuxes: 5 of 5 frames keep their RPU through MPEG-TS, the patched init segment reads back as `DOVI configuration record` profile 8 / level 6 / compatibility 1, and the stream decodes (`FragmentedMp4SegmentsTests`, `FragmentedMp4InitTests`).

## Not built yet

**Profile 7 to 8.1.** Rewriting the metadata of a profile 7 stream as 8.1 and dropping its enhancement layer gives Dolby Vision on every box that plays 8, through Dolby Vision over HLS (above). The FFmpeg in the image (7.1.4-Jellyfin) cannot convert: its `dovi_rpu` filter only strips or compresses the metadata, and `hevc_metadata=remove_dovi=1` strips the enhancement layer and metadata together. The conversion is `dovi_tool`'s mode 2 (`dovi_tool -m 2 convert --discard`), which reads raw HEVC; ported or piped, it has to keep the stream's timestamps for the segment plan. For a disc with a full enhancement layer (FEL) the result drops picture detail the layer carried and resets its mapping, and a few such discs look worse converted, so it needs a server setting to turn it off. Every client that reports `dolbyVisionProfiles` without 7 but with 8 would get it.
