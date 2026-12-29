import { useCallback, useEffect, useRef, type ReactNode } from 'react';
import { NowPlayingPill } from './NowPlayingControls';
import { isTextEntryTarget } from '../../../utils/playerKeys';
import { modalAbovePlayer } from '../../../utils/playerLayer';

const audioIcon = <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true"><line x1="4" y1="21" x2="4" y2="14" /><line x1="4" y1="10" x2="4" y2="3" /><line x1="12" y1="21" x2="12" y2="12" /><line x1="12" y1="8" x2="12" y2="3" /><line x1="20" y1="21" x2="20" y2="16" /><line x1="20" y1="12" x2="20" y2="3" /><line x1="1" y1="14" x2="7" y2="14" /><line x1="9" y1="8" x2="15" y2="8" /><line x1="17" y1="16" x2="23" y2="16" /></svg>;

interface NowPlayingAudioPillProps {
    open: boolean;
    panelId: string;
    onClick: () => void;
}

export function NowPlayingAudioPill({ open, panelId, onClick }: NowPlayingAudioPillProps) {
    return <NowPlayingPill label="Audio" title="Audio settings" active={open} expanded={open} controls={panelId} opensDialog onClick={onClick} icon={audioIcon} />;
}

interface NowPlayingAudioPanelProps {
    id: string;
    onClose: () => void;
    focusRequest?: number;
    children: ReactNode;
}

export function NowPlayingAudioPanel({ id, onClose, focusRequest = 0, children }: NowPlayingAudioPanelProps) {
    const bodyRef = useRef<HTMLDivElement>(null);
    useEffect(() => {
        const body = bodyRef.current;
        if (!body) return;
        const target = body.querySelector<HTMLElement>('[data-sleep-cancel]')
            ?? body.querySelector<HTMLElement>('[data-sleep-last="true"]')
            ?? body.querySelector<HTMLElement>('button, select, input');
        target?.focus();
    }, [focusRequest]);

    const closeRef = useRef(onClose);
    useEffect(() => { closeRef.current = onClose; }, [onClose]);
    const openedFromSleepTimerRef = useRef(focusRequest > 0);
    useEffect(() => { openedFromSleepTimerRef.current = focusRequest > 0; }, [focusRequest]);

    const close = useCallback(() => {
        closeRef.current();
        const chip = openedFromSleepTimerRef.current ? document.querySelector<HTMLElement>('[data-sleep-timer-chip]') : null;
        (chip ?? document.querySelector<HTMLElement>(`[aria-controls="${id}"]:not([data-sleep-timer-chip])`))?.focus();
    }, [id]);

    useEffect(() => {
        const onKey = (e: KeyboardEvent) => {
            if (e.key !== 'Escape' || e.defaultPrevented || isTextEntryTarget(e.target)) return;
            if (modalAbovePlayer()) return;
            e.preventDefault();
            e.stopPropagation();
            if (!e.repeat) close();
        };
        window.addEventListener('keydown', onKey, true);
        return () => window.removeEventListener('keydown', onKey, true);
    }, [close]);

    return (
        <div
            id={id}
            role="dialog"
            aria-label="Audio settings"
            className="absolute bottom-full right-4 z-20 mb-2 w-80 max-h-[calc(100dvh-var(--now-playing-controls-h)-5.5rem)] max-w-[calc(100vw-2rem)] overflow-y-auto rounded-xl p-5 md:right-8"
            style={{
                background: 'var(--vora-bg-raised)',
                border: '1px solid var(--vora-border-strong)',
                boxShadow: 'var(--vora-shadow-overlay)',
            }}
        >
            <div className="mb-4 flex items-center justify-between">
                <h3 className="m-0 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Audio settings</h3>
                <button
                    type="button"
                    onClick={close}
                    aria-label="Close"
                    className="vora-icon-button vora-focus-fill inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-full text-[var(--vora-text-muted)] transition-colors"
                >
                    <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><line x1="18" y1="6" x2="6" y2="18" /><line x1="6" y1="6" x2="18" y2="18" /></svg>
                </button>
            </div>

            <div ref={bodyRef} className="space-y-4">
                {children}
            </div>
        </div>
    );
}
