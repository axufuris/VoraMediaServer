import { useRef, useState } from 'react';
import type { PlayableMedia } from '../../contexts/usePlayer';
import { NowPlayingShell } from './NowPlaying/NowPlayingShell';
import { NowPlayingArtwork } from './NowPlaying/NowPlayingArtwork';
import { NowPlayingControlRow, NowPlayingPlayButton, NowPlayingSeekBar, NowPlayingSkipButton, NowPlayingVolume } from './NowPlaying/NowPlayingControls';
import { usePlayerKeySteps } from '../../hooks/usePlayerKeySteps';
import { NowPlayingAudioPanel, NowPlayingAudioPill } from './NowPlaying/NowPlayingAudioPanel';
import SleepTimerPicker from './NowPlaying/SleepTimerPicker';

// A podcast episode's full screen, built from the same pieces as the music and
// radio screens. Episodes are long and listened to out of order, so the
// transport is skip back / play / skip forward around a seek bar, rather than
// previous and next.
interface PodcastNowPlayingProps {
    episode: PlayableMedia;
    // Set when the episode couldn't be played, even through the address the
    // server resolved; shown under the title, as the radio screen shows its.
    streamError?: string | null;
    isPlaying: boolean;
    currentTime: number;
    duration: number;
    volume: number;
    onVolumeChange: (value: number) => void;
    onTogglePlay: () => void;
    onSeek: (seconds: number) => void;
    onSkipBack: (seconds: number) => void;
    onSkipForward: (seconds: number) => void;
    onMinimize: () => void;
    onClose: () => void;
}

const AUDIO_PANEL_ID = 'podcast-audio-settings';

const podcastIcon = <svg width="96" height="96" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M12 14a3 3 0 003-3V5a3 3 0 00-6 0v6a3 3 0 003 3zm5-3a5 5 0 01-10 0H5a7 7 0 006 6.92V21h2v-3.08A7 7 0 0019 11h-2z" /></svg>;

export default function PodcastNowPlaying({
    episode,
    streamError,
    isPlaying,
    currentTime,
    duration,
    volume,
    onVolumeChange,
    onTogglePlay,
    onSeek,
    onSkipBack,
    onSkipForward,
    onMinimize,
    onClose,
}: PodcastNowPlayingProps) {
    const playButtonRef = useRef<HTMLButtonElement>(null);
    const skips = usePlayerKeySteps(episode.serverId);
    const [audioOpen, setAudioOpen] = useState(false);
    const [audioFocusRequest, setAudioFocusRequest] = useState(0);
    const openAudioFromSleepTimer = () => {
        setAudioOpen(true);
        setAudioFocusRequest(n => n + 1);
    };

    return (
        <NowPlayingShell
            artworkKey={episode.id}
            posterUrl={episode.posterUrl}
            label="Podcast"
            onMinimize={onMinimize}
            onClose={onClose}
            onOpenSleepTimer={openAudioFromSleepTimer}
            sleepTimerPanelId={AUDIO_PANEL_ID}
            sleepTimerPanelOpen={audioOpen}
            initialFocusRef={playButtonRef}
            playerKeys={{ isPlaying, onPlayPause: onTogglePlay, volume, onVolume: onVolumeChange, onSkipForward, onSkipBackward: onSkipBack, enabled: !audioOpen, serverId: episode.serverId }}
            controls={
                <>
                    <NowPlayingSeekBar mediaKey={episode.id} currentTime={currentTime} duration={duration} onSeek={onSeek} serverId={episode.serverId} />
                    <NowPlayingControlRow
                        transport={
                            <>
                                <NowPlayingSkipButton seconds={skips.backSeconds} direction="back" onClick={() => onSkipBack(skips.backSeconds)} />
                                <NowPlayingPlayButton isPlaying={isPlaying} onClick={onTogglePlay} buttonRef={playButtonRef} />
                                <NowPlayingSkipButton seconds={skips.forwardSeconds} direction="forward" onClick={() => onSkipForward(skips.forwardSeconds)} />
                            </>
                        }
                        actions={
                            <>
                                <NowPlayingAudioPill open={audioOpen} panelId={AUDIO_PANEL_ID} onClick={() => { setAudioOpen(v => !v); setAudioFocusRequest(0); }} />
                                <NowPlayingVolume value={volume} onChange={onVolumeChange} />
                            </>
                        }
                    />
                    {audioOpen && (
                        <NowPlayingAudioPanel id={AUDIO_PANEL_ID} onClose={() => setAudioOpen(false)} focusRequest={audioFocusRequest}>
                            <SleepTimerPicker />
                        </NowPlayingAudioPanel>
                    )}
                </>
            }
        >
            <div className="flex min-h-0 min-w-0 flex-1 flex-col items-center px-8 pb-4 max-md:px-4">
                <NowPlayingArtwork
                    artworkKey={episode.id}
                    posterUrl={episode.posterUrl}
                    title={episode.title}
                    subtitle={episode.subtitle || 'Podcast'}
                    meta={streamError ? (
                        <p className="mx-auto mt-3 max-w-md text-sm" style={{ color: 'var(--vora-text-secondary)' }} role="alert">{streamError}</p>
                    ) : undefined}
                    fallbackIcon={podcastIcon}
                />
            </div>
        </NowPlayingShell>
    );
}
