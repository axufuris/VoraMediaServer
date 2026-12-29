import type { ReactNode, Ref } from 'react';
import { formatPlaybackTime } from '../../../utils/playbackTime';
import { currentPlayerKeySteps } from '../../../utils/playerKeys';
import { useHeldSeek } from '../Controls/useHeldSeek';

interface NowPlayingControlRowProps {
    transport: ReactNode;
    actions: ReactNode;
}

export function NowPlayingControlRow({ transport, actions }: NowPlayingControlRowProps) {
    return (
        <div className="flex flex-col items-center gap-3 md:grid md:grid-cols-[1fr_auto_1fr] md:items-center md:gap-6">
            <div className="hidden md:block" />
            <div className="flex items-center justify-center gap-6">{transport}</div>
            <div className="flex flex-wrap items-center justify-center gap-2 md:justify-end">{actions}</div>
        </div>
    );
}

interface NowPlayingPillProps {
    label: string;
    icon: ReactNode;
    active: boolean;
    onClick: () => void;
    title?: string;
    controls?: string;
    expanded?: boolean;
    opensDialog?: boolean;
    disabled?: boolean;
    iconOnlyOnPhone?: boolean;
}

export function NowPlayingPill({ label, icon, active, onClick, title, controls, expanded, opensDialog = false, disabled, iconOnlyOnPhone = false }: NowPlayingPillProps) {
    return (
        <button
            type="button"
            onClick={onClick}
            title={title ?? label}
            aria-pressed={expanded === undefined ? active : undefined}
            aria-expanded={expanded}
            aria-controls={controls}
            aria-haspopup={opensDialog ? 'dialog' : undefined}
            disabled={disabled}
            data-active={active}
            className={`vora-pill vora-focus-fill inline-flex h-9 cursor-pointer items-center gap-2 rounded-full px-3.5 text-sm font-medium disabled:cursor-default disabled:opacity-80 max-md:shrink-0 max-md:whitespace-nowrap${iconOnlyOnPhone ? ' max-md:w-9 max-md:justify-center max-md:px-0' : ''}`}
        >
            {icon}
            {iconOnlyOnPhone ? <span className="max-md:sr-only">{label}</span> : label}
        </button>
    );
}

interface NowPlayingSplitPillProps {
    label: string;
    icon: ReactNode;
    active: boolean;
    onClick: () => void;
    title?: string;
    menuLabel: string;
    menuTitle?: string;
    menuOpen: boolean;
    menuControls: string;
    onMenu: () => void;
    menuRef?: Ref<HTMLButtonElement>;
}

export function NowPlayingSplitPill({ label, icon, active, onClick, title, menuLabel, menuTitle, menuOpen, menuControls, onMenu, menuRef }: NowPlayingSplitPillProps) {
    return (
        <div role="group" aria-label={label} data-active={active} className="vora-split-pill h-9 rounded-full text-sm font-medium">
            <button
                type="button"
                onClick={onClick}
                title={title ?? label}
                aria-pressed={active}
                className="inline-flex cursor-pointer items-center gap-2 rounded-l-full pl-3.5 pr-2.5"
            >
                {icon}
                {label}
            </button>
            <span className="vora-split-pill-divider" aria-hidden="true" />
            <button
                ref={menuRef}
                type="button"
                onClick={onMenu}
                aria-label={menuLabel}
                title={menuTitle ?? menuLabel}
                aria-haspopup="dialog"
                aria-expanded={menuOpen}
                aria-controls={menuControls}
                className="inline-flex w-8 cursor-pointer items-center justify-center rounded-r-full pr-0.5"
            >
                <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><polyline points="18 15 12 9 6 15" /></svg>
            </button>
        </div>
    );
}

interface NowPlayingIconButtonProps {
    label: string;
    onClick: () => void;
    children: ReactNode;
    active?: boolean;
    pressed?: boolean;
    disabled?: boolean;
    emphasis?: 'primary' | 'secondary';
}

export function NowPlayingIconButton({ label, onClick, children, active = false, pressed, disabled, emphasis = 'secondary' }: NowPlayingIconButtonProps) {
    return (
        <button
            type="button"
            onClick={onClick}
            title={label}
            aria-label={label}
            aria-pressed={pressed}
            disabled={disabled}
            className={`vora-icon-button vora-focus-fill inline-flex h-10 w-10 cursor-pointer items-center justify-center rounded-full disabled:cursor-default disabled:opacity-30 ${active ? 'text-[var(--vora-accent-text)]' : emphasis === 'primary' ? 'text-[var(--vora-text-primary)]' : 'text-[var(--vora-text-muted)]'}`}
        >
            {children}
        </button>
    );
}

interface NowPlayingPlayButtonProps {
    isPlaying: boolean;
    onClick: () => void;
    buttonRef?: Ref<HTMLButtonElement>;
}

export function NowPlayingPlayButton({ isPlaying, onClick, buttonRef }: NowPlayingPlayButtonProps) {
    return (
        <button
            ref={buttonRef}
            type="button"
            onClick={onClick}
            title={isPlaying ? 'Pause' : 'Play'}
            aria-label={isPlaying ? 'Pause' : 'Play'}
            className="vora-play-button flex h-16 w-16 cursor-pointer items-center justify-center rounded-full transition-transform hover:scale-105"
            style={{ boxShadow: 'var(--vora-shadow-lg)' }}
        >
            {isPlaying ? (
                <svg width="28" height="28" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M6 4h4v16H6zM14 4h4v16h-4z" /></svg>
            ) : (
                <svg width="28" height="28" viewBox="0 0 24 24" fill="currentColor" style={{ marginLeft: 3 }} aria-hidden="true"><path d="M8 5v14l11-7z" /></svg>
            )}
        </button>
    );
}

interface NowPlayingVolumeProps {
    value: number;
    onChange: (value: number) => void;
}

export function NowPlayingVolume({ value, onChange }: NowPlayingVolumeProps) {
    const isMuted = value === 0;
    return (
        <div className="flex items-center gap-1">
            <NowPlayingIconButton label={isMuted ? 'Unmute' : 'Mute'} onClick={() => onChange(isMuted ? 0.7 : 0)}>
                <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true">
                    <polygon points="11 5 6 9 2 9 2 15 6 15 11 19 11 5" />
                    {isMuted ? (
                        <>
                            <line x1="23" y1="9" x2="17" y2="15" />
                            <line x1="17" y1="9" x2="23" y2="15" />
                        </>
                    ) : (
                        <>
                            {value >= 0.5 && <path d="M19.07 4.93a10 10 0 010 14.14" />}
                            <path d="M15.54 8.46a5 5 0 010 7.07" />
                        </>
                    )}
                </svg>
            </NowPlayingIconButton>
            <input
                type="range"
                min={0}
                max={1}
                step={0.05}
                value={value}
                onChange={e => onChange(parseFloat(e.target.value))}
                aria-label="Volume"
                className="w-24 cursor-pointer accent-[var(--vora-accent-500)]"
            />
        </div>
    );
}

interface NowPlayingSeekBarProps {
    mediaKey: string;
    currentTime: number;
    duration: number;
    onSeek: (seconds: number) => void;
    serverId?: string;
}

export function NowPlayingSeekBar({ mediaKey, currentTime, duration, onSeek, serverId }: NowPlayingSeekBarProps) {
    const { position, input } = useHeldSeek({
        mediaKey,
        currentTime,
        max: Number.isFinite(duration) ? duration : 0,
        onSeek,
        arrowStepSeconds: direction => {
            const steps = currentPlayerKeySteps(serverId);
            return direction > 0 ? steps.forwardSeconds : steps.backSeconds;
        },
    });

    return (
        <div className="mb-2 flex items-center gap-3 text-xs tabular-nums" style={{ color: 'var(--vora-text-muted)' }}>
            <span className="min-w-10 text-right">{formatPlaybackTime(position)}</span>
            <input
                {...input}
                aria-label="Playback position"
                className="flex-1 cursor-pointer accent-[var(--vora-accent-500)]"
            />
            <span className="min-w-10">{formatPlaybackTime(duration)}</span>
        </div>
    );
}

interface NowPlayingSkipButtonProps {
    seconds: number;
    direction: 'back' | 'forward';
    onClick: () => void;
}

export function NowPlayingSkipButton({ seconds, direction, onClick }: NowPlayingSkipButtonProps) {
    const path = direction === 'back'
        ? 'M12 5V1L7 6l5 5V7c3.31 0 6 2.69 6 6s-2.69 6-6 6-6-2.69-6-6H4c0 4.42 3.58 8 8 8s8-3.58 8-8-3.58-8-8-8z'
        : 'M12 5V1l5 5-5 5V7c-3.31 0-6 2.69-6 6s2.69 6 6 6 6-2.69 6-6h2c0 4.42-3.58 8-8 8s-8-3.58-8-8 3.58-8 8-8z';
    const label = direction === 'back' ? `Back ${seconds} seconds` : `Forward ${seconds} seconds`;

    return (
        <button
            type="button"
            onClick={onClick}
            title={label}
            aria-label={label}
            className="vora-icon-button vora-focus-fill relative inline-flex h-12 w-12 cursor-pointer items-center justify-center rounded-full text-[var(--vora-text-primary)]"
        >
            <svg width="32" height="32" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d={path} /></svg>
            <span className="pointer-events-none absolute inset-0 flex items-center justify-center text-[10px] font-bold" style={{ marginTop: 5 }} aria-hidden="true">{seconds}</span>
        </button>
    );
}
