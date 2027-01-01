import { useRef } from 'react';
import { useModalEscape } from '../../hooks/useModalEscape';
import { useFocusReturn, useFocusTrap } from '../../hooks/useModalFocus';
import Button from '../Client/Primitives/Button';
import CloseButton from '../Client/Primitives/CloseButton';
import IconButton from '../Client/Primitives/IconButton';
import type { VoraVoices } from '../Voices/useVoraVoices';
import { Choices, Setting, Toggle, type Choice } from './ReaderOptions';
import ReadAloudSettings from './ReadAloudSettings';
import { ZoomInIcon, ZoomOutIcon } from './ComicReaderIcons';
import type { ReadingKind } from './comicPages';
import type { ComicReaderSettings, ComicView } from './comicReaderSettings';
import type { PageFit } from './pageFit';

interface ComicReaderPanelProps {
    settings: ComicReaderSettings;
    onChange: (change: Partial<ComicReaderSettings>) => void;
    rightToLeft: boolean;
    onRightToLeft: (rightToLeft: boolean) => void;
    guided?: boolean;
    onGuided: (guided: boolean) => void;
    canReadAloud: boolean;
    voraVoices?: VoraVoices;
    kind: ReadingKind;
    zoom: number;
    onZoomStep: (direction: 1 | -1) => void;
    onZoomReset: () => void;
    onClose: () => void;
}

const VIEWS: Choice<ComicView>[] = [{ value: 'single', label: 'One page' }, { value: 'spreads', label: 'Two pages' }, { value: 'webtoon', label: 'Webtoon' }];
const BOOK_VIEWS = VIEWS.map(view => (view.value === 'webtoon' ? { ...view, label: 'Scroll' } : view));
const FITS: Choice<PageFit>[] = [
    { value: 'page', label: 'Whole page' }, { value: 'width', label: 'Width' }, { value: 'height', label: 'Height' }, { value: 'original', label: 'Original size' },
];

export default function ComicReaderPanel({ settings, onChange, rightToLeft, onRightToLeft, guided, onGuided, canReadAloud, voraVoices, kind, zoom, onZoomStep, onZoomReset, onClose }: ComicReaderPanelProps) {
    const cardRef = useRef<HTMLElement>(null);
    useModalEscape(cardRef, true, onClose);
    useFocusTrap(cardRef, true);
    useFocusReturn(true);
    const scrolls = settings.view === 'webtoon';
    const byPanel = guided === true && !scrolls;

    return (
        <div className="absolute inset-0 z-20" onClick={onClose}>
            <section
                ref={cardRef}
                role="dialog"
                aria-modal="true"
                aria-label="View options"
                onClick={event => event.stopPropagation()}
                className="vora-panel absolute right-4 top-16 flex max-h-[calc(100%-5rem)] w-[24rem] flex-col rounded-[var(--vora-shape-dialog)] text-[var(--vora-text-primary)] focus-visible:outline-none! max-md:inset-x-0 max-md:bottom-0 max-md:top-auto max-md:max-h-[75%] max-md:w-full max-md:rounded-b-none max-md:pb-[env(safe-area-inset-bottom)]"
            >
                <header className="flex items-center justify-between px-5 pb-2 pt-4">
                    <h2 className="text-base font-semibold">View options</h2>
                    <CloseButton type="button" onClick={onClose} />
                </header>
                <div className="flex flex-col gap-5 overflow-y-auto px-5 pb-5 pt-2">
                    <Choices label="Pages" options={kind === 'book' ? BOOK_VIEWS : VIEWS} value={settings.view} onPick={view => onChange({ view })} />
                    {settings.view === 'spreads' && !byPanel && <p className="-mt-3 text-xs text-[var(--vora-text-muted)]">An upright screen shows one page at a time.</p>}
                    {guided !== undefined && !scrolls && <Toggle label="Guided View" hint="Moves from panel to panel." checked={guided} onChange={onGuided} />}
                    {byPanel && <Toggle label="Show the whole page first" checked={settings.wholePageFirst} onChange={wholePageFirst => onChange({ wholePageFirst })} />}
                    {!scrolls && !byPanel && <Choices label="Fit" options={FITS} value={settings.fit} onPick={fit => onChange({ fit })} />}
                    {!byPanel && <Setting label="Zoom">
                        <IconButton type="button" surface="raised" className="h-9 w-9" aria-label="Zoom out" disabled={zoom <= 1} onClick={() => onZoomStep(-1)}><ZoomOutIcon /></IconButton>
                        <span className="w-14 text-center text-sm tabular-nums">{Math.round(zoom * 100)}%</span>
                        <IconButton type="button" surface="raised" className="h-9 w-9" aria-label="Zoom in" onClick={() => onZoomStep(1)}><ZoomInIcon /></IconButton>
                        <Button type="button" variant="ghost" size="sm" disabled={zoom === 1} onClick={onZoomReset}>Reset</Button>
                    </Setting>}
                    {!scrolls && <Toggle label="Read right to left" checked={rightToLeft} onChange={onRightToLeft} />}
                    {canReadAloud && <ReadAloudSettings voraVoices={voraVoices} settings={settings} onChange={onChange} />}
                </div>
            </section>
        </div>
    );
}
