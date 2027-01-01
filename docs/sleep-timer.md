# Sleep timer

The web's sleep timer for music, podcasts and live radio, as on Android, iOS, Apple TV and Roku. The rest of the audio player is in [`music-and-audio.md`](music-and-audio.md).

It lives in `PlayerProvider` (`useSleepTimerState` in `contexts/useSleepTimer.ts`, read through `useSleepTimer`), so it keeps counting while the player is minimized and across songs. It is held in memory only.

## Picking a time

- **Where.** At the top of each screen's **Audio** panel: `SleepTimerPicker` inside `NowPlayingAudioPanel`, a dialog with the same pill and placement on the music, podcast and radio screens.
- **Focus.** Opening the panel moves focus into it: onto **Cancel** while a timer runs, otherwise onto the remembered pick (`[data-sleep-last="true"]`). While the picker holds focus, a timer starting or ending hands it on the same way, as the button it was on goes away; once focus has left the picker, for another control or for nowhere (a click on the page, where the browser reports no new target), it stays where it went.
- **Closing.** Escape from any control but a text field (the panel's selects and sliders included) or **Close** shuts only the panel.
  - Focus goes back to the control that opened it: the Audio pill or the header chip, or the pill when that control is gone.
  - With a dialog open over the screen, Escape belongs to that dialog, and neither the panel nor the screen moves.
- **Choices.** *Stop playback after the picked duration.*, then 5, 15, 30, 45, 60 or 90 minutes (shown as *5m*, named "5m, 5 minutes" so the name starts with the words on the button, the last pick adding ", last used") and **End of current track**.
  - An audiobook says *End of current chapter* (`unit="chapter"`), and `useAudiobookPlayback` pauses at the chapter's end, but not when the listener jumps to another chapter.
  - End of current track is left off live radio, and an End of track timer is dropped when a station starts. The natives offer it on a station, where it never fires on iOS and Apple TV.
- **Remembered minutes.** The last minutes picked are kept per device (`sleepTimerStore`, `audio_last_sleep_minutes`, the natives' key; see `docs/auth-and-devices.md`), and that preset rests lit in the soft accent.
  - The default is 30, also when storage can't be read or written. Picks are kept within 1 to 240.
  - Other tabs of this browser follow through the `storage` event; `localStorage.clear()` in another tab (an event with no key) puts the default back.

## What the listener sees

- **The natives' words on every screen**, podcasts included (`sleepTimerLabels.ts`).
- **The panel**, while a timer runs, shows the banner *Sleep in m:ss* or *After current track* with **Cancel** in place of the presets.
- **The header chip** (`SleepTimerChip`) reads *Sleep in m:ss* or *End of track* beside a moon and opens the panel with focus on Cancel. It and the Audio pill carry `aria-controls` and `aria-expanded` for the panel.
  - Both say what they open: `aria-haspopup="dialog"` (`NowPlayingPill`'s `opensDialog`) and `aria-controls` with the panel's id (`NowPlayingShell`'s `sleepTimerPanelId`). *End of track* is read as "Sleep timer End of track" through a hidden prefix.
  - The panel's own fallback for giving focus back skips the chip (`[aria-controls]:not([data-sleep-timer-chip])`), so the Audio pill gets it back when the pill opened the panel.
  - On a phone it replaces the screen's title and keeps its words. The header's middle column sizes to it below `md` (`max-md:grid-cols-[1fr_auto_1fr]`), so *Sleep in 89:59* fits a 360 px screen without squeezing the moon.
  - The chip and its moon don't shrink, so from tablet width up the title beside it truncates first.
  - When the chip goes away while it has focus, focus moves to the play button, so a remote is never left with nothing focused.
- **The mini bar** shows a moon badge with the time alone or *End of track*, as the natives' mini bars do (`SleepTimerBadge`, `role="timer"`, not a control), tighter below `md`.
  - On a phone the bar is what Android's and iOS's `NowPlayingBar` show: artwork and title, the badge, Play/Pause and Close. Previous and Next (track or station), the skips, the volume, *On air* and the Expand chevron are `max-md:hidden`, so a 360 px screen keeps room for the title; the artwork and title still open the player. The artwork is a button named and titled *Expand player*, so a keyboard opens the player there too, and it takes the client's focus ring as artwork does. From tablet width up the chevron is the keyboard's way in and the artwork is left out of the tab order and the accessibility tree (`tabIndex={-1}` and `aria-hidden` through `useIsPhone`), so there is one *Expand player* stop and name at each width; a click on the artwork still opens the player, and since the bar is gone once the player opens, focus never rests on the hidden artwork: the screen it opens hands focus to its play button.
  - The bar's buttons focus as a fill, never a ring, as on the now-playing screens: Previous and Next (track or station, inline buttons in `LiveRadioPlayer`) take `vora-focus-fill` themselves, the skips, mute, the chevron and Close take it from `PlayerButtons`, and Play/Pause is a `vora-play-button`.
- **Counting down.** Labels count every second with whole seconds dropped, as the natives do: *29:59* once the first second has started, *0:00* in the last (`SleepTimeLeft`, a timeout to just past each whole second, never a poll). They read *Sleep in 0:00* through the fade.
- **Focus.** The presets, Cancel, the chip and every now-playing pill fill with `accent-500` on focus, never a ring (`docs/frontend-client-ui.md`).

## The fade and the hold

- **When the time is up it fades out over 10 seconds** (`SLEEP_FADE_MS`, as Android and iOS do; Roku pauses without a fade), set from the time elapsed so a throttled tab still ends on time, then pauses.
- **Every stop ends in the same hold** (`holdStopped`):
  - The level stays at 0, and an element outside the Web Audio graph is also `muted`. It is muted only after `pause()`, and an element in the graph never is, since muting before the pause can drop Android Chrome's media notification.
  - The player shows Play, so the listener no longer wants playback (below), and nothing the players start by themselves asks to play: the next song loading, a podcast falling back to its host's address, a station tuning in.
  - A Play sent straight to the element during the hold, by a browser without a media session (none current), is paused again at once (`notifyPlaybackStarted` from the provider's `play` listener); Play on screen takes it back.
- **Any start by the listener ends the hold** and plays at full volume (`takeBackPlayback`): Play, a song, an album, a station, the lock screen's Play. So do closing the player, a video and a reload.
- **A new element, song or slider level takes the current level** (`applyOutputVolume`), and **Cancel** during the fade puts the volume back at once.

### Where it fades

- **Music** goes through the Web Audio graph (`source → EQ → crossfade gain → sleep gain → analyser`) and fades the **sleep gain**, a `linearRampToValueAtTime` per step so it never steps near silence. So music fades on iOS Safari too, which ignores an element's volume.
  - Every play of music by the listener (`togglePlayPause`, `playMedia`, `playQueue`, `startRadio`, the lock screen's Play through `togglePlayPause`) and the element's own `play` wake the context (`wakeAudioGraph`): it is resumed in any state but `running` and `closed`, so both `suspended` and WebKit's `interrupted` (after a call or another app took the audio) come back.
  - A play of music makes the context in that same gesture if there is none yet, because iOS Safari only lets a context run from a tap, and a graph left suspended plays silence.
- **Podcasts and live radio** stay out of the graph and fade the element's volume under the slider (`setSleepLevel`; the slider never moves).
  - An episode comes from the podcast's host (or the address `GET /api/podcasts/episodes/{id}/audio` resolves, still the host's), and the server has no route that serves an episode itself, so it can't go through the graph without CORS from every host.
  - A station could, but through the graph only iOS gains a fade (every other browser fades the element's volume), and iOS Safari can stop Web Audio when the phone locks: a silent station at bedtime is worse than no fade. So radio plays on the podcasts' element, keyed `audio` (`LiveRadioPlayer` keys it `music` / `audio`), with no EQ.
  - **On iOS Safari an episode or a station pauses after the 10 seconds without an audible fade**, and is then muted, which iOS does honour.

## Loading, and Pause before anything plays

- **The players only start what the listener wants playing**, as ExoPlayer's `playWhenReady` does. `PlayerContext` keeps that wish beside `isPlaying` (`isPlayingRef`, set at once by `showPlaying`), and every player's own start goes through `playIfWanted(element)`, which calls `play()` only while it is set:
  - `LiveRadioPlayer` on a song's or an episode's `loadedmetadata` (an episode falling back to its host's address included) and on each station attach (hls.js's `MANIFEST_PARSED`, native HLS, an audio stream);
  - `WebVideoEngine` on a file, hls.js's `MANIFEST_PARSED` (and its next `MEDIA_ATTACHED` after `recoverMediaError`, which detaches and re-attaches the element, leaving it paused) and native HLS's `loadedmetadata`, given `playIfWanted` by `GlobalVideoPlayer`;
  - `LiveTvPlayer` on each channel attach, timeshift or passthrough.
  - None of the three players' elements has `autoPlay`, so nothing starts without asking.
- **What sets the wish**: Play (`togglePlayPause`), anything that starts an item (`startMedia`: a song, an album, Next, Previous, a queue row, music moving on by itself, a station, a channel, Up Next's next episode) and a `play` event that is not already overtaken by a pause (`video.paused` is checked), so a Play from outside the page plays and later attaches play too: the browser's media controls, a media key, picture-in-picture or iOS's own full-screen player.
- **What clears it**: Pause, a `pause` event from an element still in the page (a removed one, the old `<video>` of a new session or channel, gives one too and is ignored), the sleep timer's stop, the end of an item, closing the player, and a start the browser blocked (`NotAllowedError`) or one on a stream that failed (the element has an `error` and a `currentSrc`), which show Play. A `play()` refused while the address is still being worked out (`currentSrc` empty) keeps the wish, and so does one refused while an episode whose feed address failed waits for its host's (`holdPlayWish`, held by `LiveRadioPlayer` from the `error` to the host's `loadedmetadata`): Play pressed then plays the host's address when it loads, and Pause still holds. A fallback that fails too drops the wish (`giveUp`, which pauses the element first, so the bar and the sleep timer agree it has stopped), so the episode shows Play with its error, and leaving the episode for another lets go of the hold.
- **A quality, audio or subtitle change and a stream restart** (`changeStreams`, `useStreamRecovery`) keep the wish as it was, so a paused film stays paused on its new stream.
- **Pause pressed while something is still loading** (a song, an episode, a station, a video or a Live TV channel) shows Play at once (`showStopped`, as the element gives no `pause` event then) and keeps it paused when it arrives, however its data comes (a cached file or a preloaded song can jump from nothing to enough data at once) and however often its stream attaches (a station or channel attaches again when `useLivePermissions` turns the token's `canTimeshift` into the live one).
  - If the time runs out then, the timer just ends, as for music paused by hand: nothing will start it, and Play plays it at full volume.
- **The time runs out while the next song or a station is still loading.** It ends there, as on the natives: the loading element is paused and the hold starts, so the player shows Play, the song never asks to play when it arrives, and one press of Play plays it at full volume.
- **A station paused while it is still tuning in** stops its 20-second *not responding* wait and its *Tuning in…* line, and starts both again when Play takes it back (`tuningRef` in `LiveRadioPlayer`, driven by `isPlaying`).
- **A timer picked during the hold is kept**: the song still stays paused and silent when it arrives, and Play plays it at full volume with the new timer running.

## What ends a timer

- **As on Android and iOS, only Cancel (or a new pick) ends a running timer**, and once the fade has ended the timer is over.
- **Everything else leaves it running**: Next, Previous, a queue row, a new album, radio or station, the lock screen's controls, an admin's Play or Pause from the dashboard (through `togglePlayPause`, like the screen) and the volume slider.
  - During the fade the new song keeps fading and is paused at the end, and the slider only moves the level the fade starts from.
  - After the fade, any of those starts plays at full volume.
  - A press that starts nothing leaves the hold, and a Pause made while loading, as they are: a queue row that isn't there, Next at the end of a queue that doesn't repeat, and Previous with no earlier song or more than 3 seconds in, which only goes back to the start of the song. `takeBackPlayback` runs only on the paths that start something.
- **Pause during the fade** lets the fade run on and the timer end with it; Play in between plays on at the faded level.
  - Pause during a fade whose song has just ended with the next still loading (read before pausing) ends it as a stop and keeps whatever is loading paused and silent (`endForPause`).
- **Paused by hand when the time runs out**, it just ends.

## End of track

- It stops in `onEnded` before the queue or repeat moves on (repeat one included), staying on the finished song as the natives do.
- A crossfade already fading the song out is left to finish, and the crossfade gain is put back to 1; no crossfade into the next song starts while it is set.
- On the last song of a queue that doesn't repeat, the queue's Continue Listening point is cleared as when a queue ends by itself.

## When it is dropped

- When the player closes or a video plays, and End of track also when a station starts, since a station never ends.
- Switching profile (from the menu, the server list or an access change sending you to the profile list) doesn't close the player, so the timer keeps counting, as on Android and Roku.
- Signing out loads the sign-in page, which ends the player and the timer with it.

## Tests

- `contexts/PlayerContext.sleepTimer.test.tsx` — the provider with a stand-in element: the fade, the hold, Pause while loading and `playIfWanted`, what ends a timer, the remembered minutes, and the graph (a fake `AudioContext`: the sleep gain, waking a `suspended` or `interrupted` context, podcasts and stations left out).
- `contexts/PlayerContext.sleepTimer.betweenSongs.test.tsx` — the time running out between two songs, through the real player.
- `contexts/PlayerContext.podcastFallback.test.tsx` — Play and Pause pressed while an episode's host address is looked up, and Play with the error when that fails too, through the real player.
- `components/Player/engine/WebVideoEngine.test.ts` — the engine asking `playIfWanted`, again once hls.js has re-attached the video after a media error, and never calling `play()` itself.
- `components/Player/NowPlayingFullscreen.test.tsx`, `PodcastNowPlaying.test.tsx`, `RadioNowPlaying.test.tsx` — the panel, the chip and focus.
- `components/Player/LiveRadioPlayer.podcast.test.tsx` — every start asking `playIfWanted`, no `autoPlay`, the mini bar's badge, the phone bar's controls, its artwork opening the player from the keyboard, one *Expand player* stop at each width, the bar's focus fills and a station tuning in.
- `components/Player/LiveTvPlayer.focus.test.tsx` — a channel starting through `playIfWanted` once its stream is parsed, never `autoplay`; the chrome's and mini bar's focus fills; the phone mini bar's picture as its one *Expand player* stop; the full player's Play/Pause taking focus when the mini bar's picture or Maximize opens it, so Space typed after a click from the guide's search plays and pauses.
- `components/Player/GlobalVideoPlayer.focus.test.tsx`, `Panels/playerPanels.focus.test.tsx` — the video player's chrome, mini bar and panels filling on focus, tiles and selects left to their ring.
