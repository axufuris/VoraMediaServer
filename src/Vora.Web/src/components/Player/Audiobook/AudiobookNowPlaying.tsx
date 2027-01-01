import { useRef, useState, type ReactNode } from 'react';
import type { PlayableMedia } from '../../../contexts/usePlayer';
import { useSleepTimer } from '../../../contexts/useSleepTimer';
import { usePlayerKeySteps } from '../../../hooks/usePlayerKeySteps';
import { AUDIOBOOK_QUALITIES, audiobookSettingsStore, useAudiobookSettings } from '../../../utils/audiobookSettings';
import { MAX_SPEED, MIN_SPEED, SPEED_CHOICES, SPEED_STEP, speedLabel, timeLeftLabel } from '../../../utils/bookProgress';
import BookmarkList from '../../Books/BookmarkList';
import FinishedBook from '../../Books/FinishedBook';
import ChapterList from '../../Books/ChapterList';
import { useBookmarks } from '../../Books/useBookmarks';
import Button from '../../Client/Primitives/Button';
import Chip from '../../Client/Primitives/Chip';
import IconButton from '../../Client/Primitives/IconButton';
import Switch from '../../Client/Primitives/Switch';
import { NowPlayingArtwork } from '../NowPlaying/NowPlayingArtwork';
import { NowPlayingAudioPanel } from '../NowPlaying/NowPlayingAudioPanel';
import { NowPlayingIconButton, NowPlayingPill, NowPlayingPlayButton, NowPlayingSeekBar, NowPlayingSkipButton, NowPlayingVolume } from '../NowPlaying/NowPlayingControls';
import { NowPlayingShell } from '../NowPlaying/NowPlayingShell';
import SleepTimerPicker from '../NowPlaying/SleepTimerPicker';
import { bookIcon } from './bookIcon';
import type { NextBook } from './useNextBook';
import type { AudiobookPlayback } from './useAudiobookPlayback';

type SidePanel = 'chapters' | 'bookmarks';
type PopUp = 'speed' | 'sleep' | 'audio';

const POP_UP_IDS: Record<PopUp, string> = {
    speed: 'audiobook-speed',
    sleep: 'audiobook-sleep-timer',
    audio: 'audiobook-audio-settings',
};

const icon = (path: string) => (
    <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d={path} /></svg>
);
const CHAPTERS_ICON = icon('M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01');
const BOOKMARK_ICON = icon('M19 21l-7-5-7 5V5a2 2 0 012-2h10a2 2 0 012 2z');
const SPEED_ICON = icon('M12 14l4-4M3.3 17a9 9 0 1117.4 0');
const SLEEP_ICON = icon('M21 12.8A9 9 0 1111.2 3a7 7 0 009.8 9.8z');
const AUDIO_ICON = icon('M4 21v-7M4 10V3M12 21v-9M12 8V3M20 21v-5M20 12V3M1 14h6M9 8h6M17 16h6');

interface AudiobookNowPlayingProps {
    media: PlayableMedia;
    posterUrl?: string;
    playback: AudiobookPlayback;
    nextBook: NextBook;
    isPlaying: boolean;
    volume: number;
    onVolumeChange: (value: number) => void;
    onTogglePlay: () => void;
    onMinimize: () => void;
    onClose: () => void;
}

export default function AudiobookNowPlaying({ media, posterUrl, playback, nextBook, isPlaying, volume, onVolumeChange, onTogglePlay, onMinimize, onClose }: AudiobookNowPlayingProps) {
    const playButtonRef = useRef<HTMLButtonElement>(null);
    const skips = usePlayerKeySteps(media.serverId);
    const bookmarks = useBookmarks(media.id, media.serverId);
    const { sleepTimer } = useSleepTimer();
    const [side, setSide] = useState<SidePanel | null>(null);
    const [popUp, setPopUp] = useState<PopUp | null>(null);
    const [sleepFocusRequest, setSleepFocusRequest] = useState(0);
    const { chapter, chapters, position, length, speed, error, seekTo } = playback;

    const toggleSide = (panel: SidePanel) => setSide(open => (open === panel ? null : panel));
    const togglePopUp = (panel: PopUp) => {
        setSleepFocusRequest(0);
        setPopUp(open => (open === panel ? null : panel));
    };
    const skipForward = (seconds: number) => seekTo(position + seconds);
    const skipBackward = (seconds: number) => seekTo(position - seconds);

    const start = chapter?.startSeconds ?? 0;
    const end = chapter?.endSeconds ?? length;

    return (
        <NowPlayingShell
            artworkKey={media.id}
            posterUrl={posterUrl}
            label="Audiobook"
            onMinimize={onMinimize}
            onClose={onClose}
            onOpenSleepTimer={() => { setPopUp('sleep'); setSleepFocusRequest(count => count + 1); }}
            sleepTimerPanelId={POP_UP_IDS.sleep}
            sleepTimerPanelOpen={popUp === 'sleep'}
            sleepTimerUnit="chapter"
            initialFocusRef={playButtonRef}
            playerKeys={{ isPlaying, onPlayPause: onTogglePlay, volume, onVolume: onVolumeChange, onSkipForward: skipForward, onSkipBackward: skipBackward, enabled: popUp === null, serverId: media.serverId }}
            controls={
                <>
                    <NowPlayingSeekBar
                        mediaKey={`${media.id}|${chapter?.index ?? 0}`}
                        currentTime={Math.max(0, position - start)}
                        duration={Math.max(0, end - start)}
                        onSeek={seconds => seekTo(start + seconds)}
                        serverId={media.serverId}
                    />
                    <p className="m-0 mb-2 text-center text-xs tabular-nums" style={{ color: 'var(--vora-text-muted)' }}>
                        {length > 0 && !playback.hasEnded ? `${timeLeftLabel((length - position) / speed)} in the book` : '\u00a0'}
                    </p>
                    <div className="flex items-center justify-center gap-6 max-md:gap-3">
                        <NowPlayingIconButton label="Previous chapter" onClick={playback.previousChapter} disabled={chapters.length === 0} emphasis="primary">
                            <svg width="24" height="24" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M6 6h2v12H6zm3.5 6l8.5 6V6z" /></svg>
                        </NowPlayingIconButton>
                        <NowPlayingSkipButton seconds={skips.backSeconds} direction="back" onClick={() => skipBackward(skips.backSeconds)} />
                        <NowPlayingPlayButton isPlaying={isPlaying} onClick={onTogglePlay} buttonRef={playButtonRef} />
                        <NowPlayingSkipButton seconds={skips.forwardSeconds} direction="forward" onClick={() => skipForward(skips.forwardSeconds)} />
                        <NowPlayingIconButton label="Next chapter" onClick={playback.nextChapter} disabled={!playback.hasNextChapter} emphasis="primary">
                            <svg width="24" height="24" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M6 18l8.5-6L6 6v12zM16 6v12h2V6h-2z" /></svg>
                        </NowPlayingIconButton>
                    </div>
                    <div className="mt-3 flex flex-wrap items-center justify-center gap-2">
                        <NowPlayingPill label="Chapters" icon={CHAPTERS_ICON} active={side === 'chapters'} expanded={side === 'chapters'} onClick={() => toggleSide('chapters')} disabled={chapters.length === 0} iconOnlyOnPhone />
                        <NowPlayingPill label="Bookmarks" icon={BOOKMARK_ICON} active={side === 'bookmarks'} expanded={side === 'bookmarks'} onClick={() => toggleSide('bookmarks')} iconOnlyOnPhone />
                        <NowPlayingPill label={speedLabel(speed)} title="Speed" icon={SPEED_ICON} active={popUp === 'speed' || speed !== 1} expanded={popUp === 'speed'} controls={POP_UP_IDS.speed} opensDialog onClick={() => togglePopUp('speed')} />
                        <NowPlayingPill label="Sleep timer" icon={SLEEP_ICON} active={popUp === 'sleep' || sleepTimer !== null} expanded={popUp === 'sleep'} controls={POP_UP_IDS.sleep} opensDialog onClick={() => togglePopUp('sleep')} iconOnlyOnPhone />
                        <NowPlayingPill label="Audio" title="Audio settings" icon={AUDIO_ICON} active={popUp === 'audio'} expanded={popUp === 'audio'} controls={POP_UP_IDS.audio} opensDialog onClick={() => togglePopUp('audio')} iconOnlyOnPhone />
                        <NowPlayingVolume value={volume} onChange={onVolumeChange} />
                    </div>
                    {popUp === 'speed' && (
                        <NowPlayingAudioPanel id={POP_UP_IDS.speed} title="Speed" onClose={() => setPopUp(null)}>
                            <SpeedPicker speed={speed} onChange={playback.setSpeed} />
                        </NowPlayingAudioPanel>
                    )}
                    {popUp === 'sleep' && (
                        <NowPlayingAudioPanel id={POP_UP_IDS.sleep} title="Sleep timer" onClose={() => setPopUp(null)} focusRequest={sleepFocusRequest}>
                            <SleepTimerPicker unit="chapter" />
                        </NowPlayingAudioPanel>
                    )}
                    {popUp === 'audio' && (
                        <NowPlayingAudioPanel id={POP_UP_IDS.audio} onClose={() => setPopUp(null)}>
                            <AudioSettings />
                        </NowPlayingAudioPanel>
                    )}
                </>
            }
        >
            <div className="flex min-h-0 min-w-0 flex-1 flex-col items-center px-8 pb-4 max-md:px-4">
                {playback.hasEnded && !error ? (
                    <div className="flex min-h-0 w-full flex-1 overflow-y-auto">
                        <div className="m-auto">
                            <FinishedBook title={media.title} upNext={nextBook.upNext} serverId={media.serverId} secondsLeft={nextBook.secondsLeft} onStay={nextBook.cancel} onLeaving={() => { nextBook.cancel(); onMinimize(); }} />
                        </div>
                    </div>
                ) : (
                    <NowPlayingArtwork
                        artworkKey={media.id}
                        posterUrl={posterUrl}
                        title={media.title}
                        subtitle={media.subtitle}
                        meta={error ? (
                            <p className="mx-auto mt-3 max-w-md text-sm" style={{ color: 'var(--vora-text-secondary)' }} role="alert">{error}</p>
                        ) : (
                            <p className="m-0 mt-1.5 truncate text-sm" style={{ color: 'var(--vora-text-muted)' }}>{chapter?.title ?? '\u00a0'}</p>
                        )}
                        fallbackIcon={bookIcon(96)}
                    />
                )}
            </div>
            {side === 'chapters' && (
                <PlayerSidePanel title="Chapters" onClose={() => setSide(null)}>
                    <ChapterList chapters={chapters} currentIndex={chapter?.index} followCurrent onSelect={selected => seekTo(selected.startSeconds)} />
                </PlayerSidePanel>
            )}
            {side === 'bookmarks' && (
                <PlayerSidePanel
                    title="Bookmarks"
                    onClose={() => setSide(null)}
                    action={<Button type="button" size="xs" onClick={() => { void bookmarks.add(position); }}>Add bookmark</Button>}
                >
                    {bookmarks.items.length === 0
                        ? <p className="m-0 p-4 text-sm" style={{ color: 'var(--vora-text-muted)' }}>No bookmarks yet. Add one to come back to this place.</p>
                        : <BookmarkList bookmarks={bookmarks} onSelect={bookmark => seekTo(bookmark.positionSeconds)} />}
                </PlayerSidePanel>
            )}
        </NowPlayingShell>
    );
}

function PlayerSidePanel({ title, action, onClose, children }: { title: string; action?: ReactNode; onClose: () => void; children: ReactNode }) {
    return (
        <aside
            aria-label={title}
            className="flex w-[340px] shrink-0 flex-col max-md:absolute max-md:inset-0 max-md:z-20 max-md:w-full max-md:bg-[var(--vora-bg-surface)]!"
            style={{ background: 'color-mix(in srgb, var(--vora-bg-surface) 80%, transparent)', borderLeft: '1px solid var(--vora-border-subtle)' }}
        >
            <div className="flex items-center justify-between gap-2 px-4 py-3" style={{ borderBottom: '1px solid var(--vora-border-subtle)' }}>
                <span className="text-xs font-semibold uppercase tracking-widest" style={{ color: 'var(--vora-text-muted)' }}>{title}</span>
                <div className="flex items-center gap-2">
                    {action}
                    <IconButton type="button" aria-label={`Close ${title.toLowerCase()}`} onClick={onClose} className="h-8 w-8">
                        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true"><path d="M18 6L6 18M6 6l12 12" /></svg>
                    </IconButton>
                </div>
            </div>
            <div className="min-h-0 flex-1 overflow-y-auto p-2">{children}</div>
        </aside>
    );
}

function SpeedPicker({ speed, onChange }: { speed: number; onChange: (speed: number) => void }) {
    return (
        <div role="group" aria-label="Speed">
            <div className="mb-3 flex items-center justify-center gap-4">
                <IconButton type="button" shape="square" surface="raised" aria-label="Slower" disabled={speed <= MIN_SPEED} onClick={() => onChange(speed - SPEED_STEP)} className="h-9 w-9">−</IconButton>
                <span role="status" className="min-w-16 text-center text-xl font-semibold tabular-nums" style={{ color: 'var(--vora-text-primary)' }}>{speedLabel(speed)}</span>
                <IconButton type="button" shape="square" surface="raised" aria-label="Faster" disabled={speed >= MAX_SPEED} onClick={() => onChange(speed + SPEED_STEP)} className="h-9 w-9">+</IconButton>
            </div>
            <div className="grid grid-cols-4 gap-1.5">
                {SPEED_CHOICES.map(choice => (
                    <Chip key={choice} type="button" size="tile" selected={choice === speed} aria-pressed={choice === speed} onClick={() => onChange(choice)}>{speedLabel(choice)}</Chip>
                ))}
            </div>
            <p className="m-0 mt-3 text-xs" style={{ color: 'var(--vora-text-muted)' }}>Kept for this book on every device.</p>
        </div>
    );
}

function AudioSettings() {
    const settings = useAudiobookSettings();
    const heading = 'mb-1.5 text-xs font-semibold uppercase tracking-wider';
    return (
        <>
            <div role="group" aria-label="Streaming quality">
                <div className={heading} style={{ color: 'var(--vora-text-muted)' }}>Streaming quality</div>
                <div className="grid gap-1.5">
                    {AUDIOBOOK_QUALITIES.map(quality => (
                        <Chip key={quality.value} type="button" size="tile" selected={quality.value === settings.quality} aria-pressed={quality.value === settings.quality} onClick={() => audiobookSettingsStore.set({ quality: quality.value })}>
                            {quality.label}
                        </Chip>
                    ))}
                </div>
            </div>
            <SettingSwitch label="Skip silence" detail="Hurries through long pauses." checked={settings.skipSilence} onChange={skipSilence => audiobookSettingsStore.set({ skipSilence })} />
            <SettingSwitch label="Boost voices" detail="Makes quiet speech louder and clearer." checked={settings.boostVoices} onChange={boostVoices => audiobookSettingsStore.set({ boostVoices })} />
            <SettingSwitch label="Rewind after a pause" detail="Goes back a few seconds, more after a longer break." checked={settings.rewindAfterPause} onChange={rewindAfterPause => audiobookSettingsStore.set({ rewindAfterPause })} />
            <p className="m-0 text-xs" style={{ color: 'var(--vora-text-muted)' }}>These apply to every book on this device.</p>
        </>
    );
}

function SettingSwitch({ label, detail, checked, onChange }: { label: string; detail: string; checked: boolean; onChange: (checked: boolean) => void }) {
    return (
        <div className="flex items-center justify-between gap-4">
            <div className="min-w-0">
                <div className="text-sm font-medium" style={{ color: 'var(--vora-text-primary)' }}>{label}</div>
                <div className="text-xs" style={{ color: 'var(--vora-text-muted)' }}>{detail}</div>
            </div>
            <Switch checked={checked} onChange={onChange} aria-label={label} />
        </div>
    );
}
