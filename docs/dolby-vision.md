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

The clients' own direct-play checks (badges, the quality panel, track chips) follow the same rule: `decodesDolbyVision` in `utils/playbackDecision.ts` on the web.

## The decision

In `BestPathDecisionManager`, for the chosen video track:

1. `RenderableHdrFormats(HdrType)` lists what the file can show: Dolby Vision plus the picture underneath.
2. Dolby Vision is struck from that list when the client's decoder does not play the file's profile (`DolbyVisionDelivery.Decodes`; an unknown profile counts as 5 for `DoVi`, 8 otherwise). A profile 7 file on a Dolby Vision box that does not play 7 is then an HDR10 file: it plays as it is on an HDR10 screen.
3. **Dolby Vision reaches the screen only from the file itself.** Vora's HLS is MPEG-TS with no Dolby Vision signalling in the playlist, so a decoder fed a remux takes it for plain HEVC. A stream copied into HLS shows the picture underneath.
4. **Profile 5 is never copied into HLS.** With no picture underneath it would play in the wrong colours, so where the stream has to be HLS (a remux, or audio that needs converting) the video is converted and tone-mapped (`dolbyVisionLostInHls`, reason "Dolby Vision with no HDR10 or HLG picture underneath only plays from the original file, and the stream has to be HLS"). It counts like video re-encoded for an HLS player that cannot take the codec: the same penalty, so a track that avoids it wins.
5. `OutputHdrType` is what reaches the screen (`DolbyVisionDelivery.Delivered`): the full label on a Direct Play that shows Dolby Vision, otherwise the picture underneath (`DoVi/HDR10` becomes `HDR10`). Playback info, Now Playing and the history show that.

A client that reports no HDR formats at all is not judged on HDR, as before.

The decision matrix (`tests/Vora.Application.Tests/Streaming/Matrix/`) pins this with profile 5, 7 and 8 files, a Roku that reports `[5, 8]` and an Android TV whose decoder plays `[5, 7, 8]`:

- Dolby Vision reaches the screen only from the file itself, on a screen that shows it, through a decoder that plays the file's profile.
- A file played as it is says Dolby Vision when the screen and the decoder show it.
- Dolby Vision that cannot be shown plays the HDR10 picture underneath when the video is not converted.
- Dolby Vision with no HDR10 picture underneath is never copied into an HLS stream.

## Not built yet

**Dolby Vision over HLS.** A remux could keep Dolby Vision if the segments were fMP4 (Apple and Roku only take Dolby Vision in HLS from fMP4) with the Dolby Vision configuration in the init segment, and the playlist named it (`CODECS="dvh1.08.06"`, or for a profile 8.1 stream `CODECS="hvc1…"` with `SUPPLEMENTAL-CODECS="dvh1.08.06/db1p"` and `VIDEO-RANGE=PQ`). The copied-video path cuts segments with FFmpeg's segment muxer at the file's keyframes and has to write identical segments after every seek-restart (`docs/streaming.md`), and fMP4 adds an init segment and `tfdt` times that must line up across restarts. Until this exists, steps 3 and 4 above stand.

**Profile 7 to 8.1.** Rewriting the metadata of a profile 7 stream as 8.1 and dropping its enhancement layer gives Dolby Vision on every box that plays 8. It needs Dolby Vision over HLS first, or the converted stream still arrives as HDR10. The FFmpeg in the image (7.1.4-Jellyfin) cannot convert: its `dovi_rpu` filter only strips or compresses the metadata, and `hevc_metadata=remove_dovi=1` strips the enhancement layer and metadata together. The conversion is `dovi_tool`'s mode 2 (`dovi_tool -m 2 convert --discard`), which reads raw HEVC; ported or piped, it has to keep the stream's timestamps for the segment plan. For a disc with a full enhancement layer (FEL) the result drops picture detail the layer carried and resets its mapping, and a few such discs look worse converted, so it needs a server setting to turn it off. Every client that reports `dolbyVisionProfiles` without 7 but with 8 would get it.
