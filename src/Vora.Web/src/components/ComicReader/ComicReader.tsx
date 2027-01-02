import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { flushSync } from 'react-dom';
import { useLatestCallback } from '../../hooks/useLatestCallback';
import { topModalCard } from '../../hooks/useModalEscape';
import { useFocusReturn, useFocusTrap } from '../../hooks/useModalFocus';
import CloseButton from '../Client/Primitives/CloseButton';
import IconButton from '../Client/Primitives/IconButton';
import { useFullscreen } from '../Player/Controls/useFullscreen';
import ComicEnding, { type NextComic } from './ComicEnding';
import ComicGuidedView from './ComicGuidedView';
import ComicPageStrip from './ComicPageStrip';
import ComicPageView from './ComicPageView';
import { FullScreenIcon, GuidedIcon, HelpIcon, LeftIcon, PagesIcon, ReadAloudIcon, RightIcon } from './ComicReaderIcons';
import ComicReaderPanel from './ComicReaderPanel';
import ComicReaderTips from './ComicReaderTips';
import ComicScrollView, { type PageJump } from './ComicScrollView';
import { addressesAround, buildSpreads, sizeOf, spreadHolding, type ComicReaderPage, type ReadingKind, type PageSize, type PageSizes } from './comicPages';
import { useComicReaderSettings, type ComicView } from './comicReaderSettings';
import { guidedSteps, stepAt, type ComicPanel, type GuidedStep } from './guidedView';
import { steppedZoom } from './pageFit';
import type { ContentsEntry } from '../../reader/bookMap';
import ReaderContentsPanel from '../Reader/ReaderContentsPanel';
import { BookmarkIcon, ContentsIcon, NotesIcon } from '../Reader/ReaderIcons';
import { hasDeviceVoice } from '../Voices/deviceVoice';
import { useSpeaker, voiceNameFor } from '../Voices/useSpeaker';
import type { AloudMissing } from '../Voices/useAloudHint';
import { profileSpeed } from '../Voices/aloudSpeed';
import type { VoraVoices } from '../Voices/useVoraVoices';
import { languageOf, type ComicTextRegion } from './spokenText';
import { usePageFinds, type FindOnPage } from './usePageFinds';
import { useReadAloud, type PlacedText } from './useReadAloud';
import type { TurnSide } from './usePageGestures';
import { usePagesAhead } from './usePagesAhead';
import { useReaderBars } from './useReaderBars';
import { useViewSize } from './useViewSize';

interface ComicReaderProps {
    title: string;
    pages: ComicReaderPage[];
    startPage?: number;
    rightToLeft?: boolean;
    onProgress: (page: number, progress: number) => void;
    onClose: () => void;
    onPageFailed?: (page: number) => void;
    onAloudChange?: (voice: string | null) => void;
    onAloudMissing?: (missing: AloudMissing) => void;
    next?: NextComic;
    findPanels?: FindOnPage<ComicPanel>;
    findText?: FindOnPage<ComicTextRegion>;
    voraVoices?: VoraVoices;
    startsGuided?: boolean;
    onGuidedChange?: (guided: boolean) => void;
    ownView?: ComicView;
    onOwnView?: (view: ComicView) => void;
    kind?: ReadingKind;
    bookTools?: BookTools;
    endingContent?: ReactNode;
}

export interface BookTools {
    contents: ContentsEntry[];
    isBookmarked: (page: number) => boolean;
    onBookmark: (page: number) => void;
    notesPanel: (page: number, goTo: (page: number) => void, onClose: () => void) => ReactNode;
}

const SCREEN_STEP = 0.85;
const ARROW_STEP_PX = 100;
const QUIET_PAGE_MS = 2500;
const QUIET_PANEL_MS = 1200;
const NO_PAGES: string[] = [];

export default function ComicReader({ title, pages, startPage = 0, rightToLeft: startsRightToLeft = false, onProgress, onClose, onPageFailed, onAloudChange, onAloudMissing, next, findPanels, findText, voraVoices, startsGuided = false, onGuidedChange, ownView, onOwnView, kind = 'comic', bookTools, endingContent }: ComicReaderProps) {
    const rootRef = useRef<HTMLDivElement>(null);
    const viewRef = useRef<HTMLDivElement>(null);
    const view = useViewSize(viewRef);
    const [settings, changeSettings] = useComicReaderSettings(profileSpeed(voraVoices), ownView, onOwnView);
    const [rightToLeft, setRightToLeft] = useState(startsRightToLeft);
    const [page, setPage] = useState(() => Math.max(0, pages.findIndex(each => each.index === startPage)));
    const [jump, setJump] = useState<PageJump>(() => ({ page, id: 0 }));
    const [seen, setSeen] = useState<number | null>(null);
    const [ended, setEnded] = useState(false);
    const [guidedOn, setGuidedOn] = useState(startsGuided);
    const [step, setStep] = useState<GuidedStep>(0);
    const [aloudOn, setAloudOn] = useState(false);
    const [aloudFailed, setAloudFailed] = useState(false);
    const [zoom, setZoom] = useState(1);
    const [measured, setMeasured] = useState<PageSizes>({});
    const [panelOpen, setPanelOpen] = useState(false);
    const [bookPanel, setBookPanel] = useState<'contents' | 'notes' | null>(null);
    const [tipsOpen, setTipsOpen] = useState(!settings.tipsSeen);
    const bars = useReaderBars(rootRef);
    const toggleFullscreen = useFullscreen(rootRef);
    const fullscreen = useCallback(() => void toggleFullscreen().catch(() => undefined), [toggleFullscreen]);
    useFocusTrap(rootRef, true);
    useFocusReturn(true);

    const scrolls = settings.view === 'webtoon';
    const guided = guidedOn && findPanels !== undefined && !scrolls;
    const inPairs = settings.view === 'spreads' && !guided && view.width > view.height;
    const spreads = useMemo(() => buildSpreads(pages, inPairs, measured), [pages, inPairs, measured]);
    const at = spreadHolding(spreads, page);
    const spread = scrolls ? [page] : spreads[at] ?? NO_SPREAD;
    const barsShown = bars.shown || panelOpen || tipsOpen || bookPanel !== null || pages.length === 0;
    const pagesRead = scrolls ? seen : ended ? pages.length : spread[spread.length - 1] + 1;

    usePagesAhead(scrolls || pages.length === 0 ? NO_PAGES : addressesAround(pages, spread));

    const panelsOn = usePageFinds({
        what: 'panels', pages, addressOf: panelsOf, rightToLeft, find: guided ? findPanels : undefined, isEmptyWhenFailed: true, onFailed: onPageFailed,
        around: guided ? [page, page + 1, page - 1].filter(each => each >= 0 && each < pages.length) : NO_SPREAD,
    });
    const steps = guidedSteps(guided ? panelsOn(page) : undefined, settings.wholePageFirst);
    const stepNow = stepAt(step, steps.length);
    const panel = steps[stepNow] ?? null;

    const canSpeak = hasDeviceVoice() || voraVoices !== undefined;
    const hasText = pages.some(each => each.textAddress);
    const canReadAloud = findText !== undefined && canSpeak && hasText;
    const aloud = aloudOn && canReadAloud && !ended && !panelOpen && !tipsOpen;
    const textOn = usePageFinds({
        what: 'text', pages, addressOf: textOf, rightToLeft, find: aloud ? findText : undefined, isEmptyWhenFailed: false, onFailed: onPageFailed,
        around: aloud ? [...spread, spread[spread.length - 1] + 1].filter(each => each < pages.length) : NO_SPREAD,
    });
    const isWholeFirst = guided && panel === null && steps.length > 1;
    const waitsForPanels = guided && panelsOn(page) === undefined;
    const panelRead = guided && panel ? stepNow - (settings.wholePageFirst ? 1 : 0) : null;
    const speaker = useSpeaker(voraVoices);
    const isRead = (text: ComicTextRegion) => settings.readSounds || text.kind !== 'Sound';
    const pageAfter = spread[spread.length - 1] + 1;
    const textsShown = (): PlacedText[] | undefined => {
        if (isWholeFirst) return [];
        const byPage = spread.map(at => textOn(at)?.map(text => ({ ...text, page: at })));
        if (waitsForPanels || byPage.some(texts => texts === undefined)) return undefined;
        return byPage.flatMap(texts => texts ?? []).filter(text => isRead(text) && (panelRead === null || (text.panel ?? 0) === panelRead));
    };
    const textsAfter = (): PlacedText[] => {
        const inLaterPanels = panelRead === null ? [] : textOn(page)?.filter(text => (text.panel ?? 0) > panelRead).map(text => ({ ...text, page })) ?? [];
        return [...inLaterPanels, ...textOn(pageAfter)?.map(text => ({ ...text, page: pageAfter })) ?? []].filter(isRead);
    };
    const spoken = useReadAloud({
        on: aloud,
        speaker,
        upcoming: aloud ? textsAfter() : undefined,
        scene: { key: `${spread.join('-')}|${guided ? stepNow : ''}|${rightToLeft}`, texts: aloud ? textsShown() : undefined, quietMs: guided && steps.length > 1 ? QUIET_PANEL_MS : QUIET_PAGE_MS },
        voiceFor: text => ({
            voice: text.kind === 'Caption' ? settings.narratorVoice : settings.dialogueVoice,
            language: languageOf(text.text),
            speed: settings.speed,
            isNarrator: text.kind === 'Caption',
        }),
        onDone: () => {
            if (scrolls && page === pages.length - 1) setAloudOn(false);
            else turn(1);
        },
        onStuck: () => {
            setAloudOn(false);
            setAloudFailed(true);
        },
    });
    const changeAloud = (on: boolean) => {
        setAloudFailed(false);
        setAloudOn(on);
        if (on) bars.hide();
    };

    const aloudVoice = aloud ? voiceNameFor({ voice: settings.dialogueVoice, isNarrator: false }, voraVoices) : null;
    const reportAloud = useLatestCallback((name: string | null) => onAloudChange?.(name));
    useEffect(() => reportAloud(aloudVoice), [aloudVoice, reportAloud]);

    const pageIndex = pages[spread[0]]?.index ?? 0;
    const isBookmarked = bookTools?.isBookmarked(pageIndex) === true;
    const goToIndex = (index: number) => goTo(Math.max(0, pages.findIndex(each => each.index === index)));
    const reportProgress = useLatestCallback(onProgress);
    const shownPage = pages[pagesRead === pages.length ? pages.length - 1 : spread[spread.length - 1]]?.index;
    useEffect(() => {
        if (shownPage !== undefined && pagesRead !== null) reportProgress(shownPage, pagesRead / pages.length);
    }, [shownPage, pagesRead, pages.length, reportProgress]);

    useLayoutEffect(() => { rootRef.current?.focus({ preventScroll: true }); }, []);
    useEffect(() => {
        const root = rootRef.current;
        if (!barsShown && root && (document.activeElement === document.body || document.activeElement?.closest('[data-reader-bar]'))) root.focus({ preventScroll: true });
    }, [barsShown]);

    const goTo = (target: number, from: GuidedStep = 0) => {
        setStep(from);
        setEnded(false);
        setZoom(1);
        setPage(target);
        setJump(before => ({ page: target, id: before.id + 1 }));
    };
    const turn = (by: 1 | -1) => {
        if (pages.length === 0) return;
        if (scrolls) return goTo(Math.min(pages.length - 1, Math.max(0, page + by)));
        if (ended) return by < 0 ? setEnded(false) : undefined;
        const waiting = guided && panelsOn(page) === undefined;
        if (guided && (by > 0 ? waiting || stepNow + 1 < steps.length : stepNow > 0)) {
            return setStep(waiting ? (settings.wholePageFirst ? 1 : 0) : stepNow + by);
        }
        const target = spreads[at + by];
        if (target && !(guided && by > 0 && pages[target[0]].isCredits)) goTo(target[0], by > 0 ? 0 : 'last');
        else if (by > 0) {
            setZoom(1);
            setAloudOn(false);
            setEnded(true);
        }
    };
    const changeGuided = (on: boolean) => {
        setGuidedOn(on);
        setStep(0);
        setZoom(1);
        onGuidedChange?.(on);
    };
    const zoomStep = (direction: 1 | -1) => { if (!guided) setZoom(now => steppedZoom(now, direction)); };
    const turnTowards = (side: TurnSide) => turn((side === 'right') !== (rightToLeft && !scrolls) ? 1 : -1);
    const turnFromPage = (side: TurnSide) => {
        bars.hide();
        turnTowards(side);
    };

    const scrollOn = (by: 1 | -1) => {
        const node = viewRef.current;
        if (!node) return;
        const room = by > 0 ? node.scrollHeight - node.clientHeight - node.scrollTop : node.scrollTop;
        if (scrolls || (!ended && room > 4)) node.scrollBy({ top: by * node.clientHeight * SCREEN_STEP });
        else turn(by);
    };

    const onKeyDown = useLatestCallback((event: KeyboardEvent) => {
        if (topModalCard()) return;
        if (event.key === 'Tab') {
            if (!barsShown) flushSync(bars.show);
            return;
        }
        if (event.altKey || event.ctrlKey || event.metaKey) return;
        const onControl = event.target instanceof Element && event.target.closest('button') !== null;
        if (onControl && (event.key === ' ' || event.key === 'Enter')) return;
        const act = (work: () => void, hidesBars = false) => {
            event.preventDefault();
            event.stopPropagation();
            if (hidesBars) bars.hide();
            work();
        };
        switch (event.key) {
            case 'Escape': return act(onClose);
            case 'ArrowLeft': return act(() => turnTowards('left'), true);
            case 'ArrowRight': return act(() => turnTowards('right'), true);
            case 'ArrowUp': return act(() => viewRef.current?.scrollBy({ top: -ARROW_STEP_PX }));
            case 'ArrowDown': return act(() => viewRef.current?.scrollBy({ top: ARROW_STEP_PX }));
            case 'PageUp': return act(() => scrollOn(-1), true);
            case 'PageDown': return act(() => scrollOn(1), true);
            case ' ': return act(() => scrollOn(event.shiftKey ? -1 : 1), true);
            case 'Home': return act(() => goTo(0), true);
            case 'End': return act(() => goTo(pages.length - 1), true);
            case '+':
            case '=': return act(() => zoomStep(1));
            case '-': return act(() => zoomStep(-1));
            case '0': return act(() => setZoom(1));
            case 'g':
            case 'G': return findPanels && !scrolls ? act(() => changeGuided(!guided)) : undefined;
            case 'r':
            case 'R': return canReadAloud && !ended ? act(() => changeAloud(!aloudOn)) : undefined;
            case 'b':
            case 'B': return bookTools && !ended ? act(() => bookTools.onBookmark(pageIndex)) : undefined;
            case 'f':
            case 'F': return act(fullscreen);
        }
    });
    useEffect(() => {
        window.addEventListener('keydown', onKeyDown, true);
        return () => window.removeEventListener('keydown', onKeyDown, true);
    }, [onKeyDown]);

    const onMeasured = useCallback((which: number, size: PageSize) => setMeasured(before => ({ ...before, [which]: size })), []);
    const onPlace = useCallback((which: number, pagesSeen: number) => {
        setPage(which);
        setSeen(pagesSeen);
    }, []);
    const changeView = (change: Partial<typeof settings>) => {
        if (change.view && change.view !== settings.view) {
            setSeen(null);
            goTo(page);
        }
        changeSettings(change);
    };

    const numbers = spread.map(each => (pages[each]?.index ?? 0) + 1).join('–');
    const where = pages.length === 0 ? '' : ended ? 'The end' : `Page ${numbers} of ${pages.length}${panel ? ` · Panel ${stepNow - (settings.wholePageFirst ? 1 : 0) + 1} of ${steps.length - (settings.wholePageFirst ? 1 : 0)}` : ''}`;
    const ending = <ComicEnding title={title} onBack={scrolls ? undefined : () => setEnded(false)} next={next} onClose={onClose} kind={kind}>{endingContent}</ComicEnding>;
    const atStart = (page === 0 || at === 0) && !(guided && stepNow > 0);
    const bar = `absolute inset-x-0 z-10 flex items-center gap-2 border-[var(--vora-border-subtle)] bg-[var(--vora-bg-raised)] px-4 text-[var(--vora-text-primary)] transition-opacity duration-200 motion-reduce:transition-none max-md:px-2 ${barsShown ? '' : 'pointer-events-none opacity-0'}`;

    return (
        <div
            ref={rootRef}
            data-vora-client=""
            role="region"
            aria-label={title}
            tabIndex={-1}
            onPointerMove={bars.onPointerMove}
            className="fixed inset-0 z-[200] overflow-hidden bg-[var(--vora-bg-canvas)] outline-none!"
        >
            <div ref={viewRef} data-comic-view="" className="absolute inset-0 touch-pan-x touch-pan-y overflow-auto overscroll-contain [scrollbar-width:none]">
                {pages.length === 0 && <p className="flex h-full items-center justify-center text-sm text-[var(--vora-text-muted)]">This {kind} has no pages.</p>}
                {pages.length > 0 && scrolls && (
                    <ComicScrollView viewRef={viewRef} view={view} pages={pages} measured={measured} jump={jump} zoom={zoom} onZoom={setZoom} onTap={bars.toggle} onPlace={onPlace} onMeasured={onMeasured} onFailed={onPageFailed} ending={ending} spoken={spoken} />
                )}
                {pages.length > 0 && guided && !ended && (
                    <ComicGuidedView
                        viewRef={viewRef} view={view} page={pages[page]} size={sizeOf(pages, page, measured)} panel={panel} spoken={spoken}
                        onTurn={turnFromPage} onTap={bars.toggle} onMeasured={size => onMeasured(page, size)} onFailed={onPageFailed}
                    />
                )}
                {pages.length > 0 && !scrolls && !guided && !ended && (
                    <ComicPageView
                        viewRef={viewRef} view={view} pages={pages} spread={spread} measured={measured} fit={settings.fit} rightToLeft={rightToLeft}
                        zoom={zoom} onZoom={setZoom} onTurn={turnFromPage} onTap={bars.toggle} onMeasured={onMeasured} onFailed={onPageFailed} spoken={spoken}
                    />
                )}
                {ended && !scrolls && <div className="flex min-h-full items-center justify-center">{ending}</div>}
            </div>

            <p role="status" className="sr-only">{where}</p>
            {(aloudFailed || (aloud && !spoken && textsShown() === undefined)) && (
                <p role={aloudFailed ? 'alert' : undefined} className="vora-panel pointer-events-none absolute bottom-20 left-1/2 z-10 w-max max-w-[90%] -translate-x-1/2 rounded-full px-4 py-2 text-sm text-[var(--vora-text-primary)]">
                    {aloudFailed ? "This page can't be read aloud right now." : 'Getting the text on this page…'}
                </p>
            )}

            <header data-reader-bar="" inert={!barsShown} className={`${bar} top-0 h-14 border-b`}>
                <CloseButton type="button" aria-label={`Close ${kind}`} onClick={onClose} />
                <div className="min-w-0 flex-1">
                    <p className="truncate text-sm font-semibold">{title}</p>
                    <p className="truncate text-xs text-[var(--vora-text-muted)]">{where}{zoom > 1 && ` · ${Math.round(zoom * 100)}%`}</p>
                </div>
                {findPanels && !scrolls && <IconButton type="button" className="h-10 w-10" surface={guided ? 'accent' : 'plain'} aria-pressed={guided} aria-label="Guided View" title="Guided View" onClick={() => changeGuided(!guided)}><GuidedIcon /></IconButton>}
                {canReadAloud && <IconButton type="button" className="h-10 w-10" surface={aloudOn ? 'accent' : 'plain'} aria-pressed={aloudOn} disabled={ended} aria-label="Read aloud" title="Read aloud" onClick={() => changeAloud(!aloudOn)}><ReadAloudIcon /></IconButton>}
                {!canReadAloud && onAloudMissing && <IconButton type="button" className="h-10 w-10" aria-label="Read aloud" title="Read aloud" onClick={() => onAloudMissing({ text: !hasText, voice: !canSpeak })}><ReadAloudIcon /></IconButton>}
                {bookTools && bookTools.contents.length > 0 && <IconButton type="button" className="h-10 w-10" aria-label="Contents" title="Contents" onClick={() => setBookPanel('contents')}><ContentsIcon /></IconButton>}
                {bookTools && <IconButton type="button" className="h-10 w-10" aria-pressed={isBookmarked} disabled={ended} aria-label={isBookmarked ? 'Remove the bookmark from this page' : 'Bookmark this page'} title={isBookmarked ? 'Remove the bookmark from this page' : 'Bookmark this page'} onClick={() => bookTools.onBookmark(pageIndex)}><BookmarkIcon filled={isBookmarked} /></IconButton>}
                {bookTools && <IconButton type="button" className="h-10 w-10" aria-label="Notes and bookmarks" title="Notes and bookmarks" onClick={() => setBookPanel('notes')}><NotesIcon /></IconButton>}
                <IconButton type="button" className="h-10 w-10" aria-label="View options" title="View options" onClick={() => setPanelOpen(true)}><PagesIcon /></IconButton>
                <IconButton type="button" className="h-10 w-10 max-md:hidden" aria-label="Full screen" title="Full screen" onClick={fullscreen}><FullScreenIcon /></IconButton>
                <IconButton type="button" className="h-10 w-10" aria-label="Reading tips" title="Reading tips" onClick={() => setTipsOpen(true)}><HelpIcon /></IconButton>
            </header>

            {pages.length > 0 && (
                <footer data-reader-bar="" inert={!barsShown} className={`${bar} bottom-0 border-t pb-[env(safe-area-inset-bottom)]`}>
                    <TurnButton side="left" next={rightToLeft && !scrolls} unit={guided ? 'panel' : 'page'} disabled={!(rightToLeft && !scrolls) && atStart && !ended} onTurn={turnTowards} />
                    <ComicPageStrip pages={pages} measured={measured} current={ended ? NO_SPREAD : spread} rightToLeft={rightToLeft && !scrolls} onPick={goTo} />
                    <TurnButton side="right" next={!rightToLeft || scrolls} unit={guided ? 'panel' : 'page'} disabled={rightToLeft && !scrolls && atStart && !ended} onTurn={turnTowards} />
                </footer>
            )}

            {panelOpen && (
                <ComicReaderPanel
                    settings={settings} onChange={changeView} rightToLeft={rightToLeft} onRightToLeft={setRightToLeft}
                    guided={findPanels && guidedOn} onGuided={changeGuided}
                    canReadAloud={canReadAloud} voraVoices={voraVoices} kind={kind}
                    zoom={zoom} onZoomStep={zoomStep} onZoomReset={() => setZoom(1)} onClose={() => setPanelOpen(false)}
                />
            )}
            {bookPanel === 'contents' && bookTools && (
                <ReaderContentsPanel
                    contents={bookTools.contents} current={bookTools.contents.findLastIndex(entry => entry.start <= pageIndex)}
                    onPick={entry => { goToIndex(entry.start); setBookPanel(null); }} onStart={() => { goTo(0); setBookPanel(null); }} onClose={() => setBookPanel(null)}
                />
            )}
            {bookPanel === 'notes' && bookTools?.notesPanel(pageIndex, index => { goToIndex(index); setBookPanel(null); }, () => setBookPanel(null))}
            {tipsOpen && <ComicReaderTips scrolls={scrolls} guided={findPanels && guided} canReadAloud={canReadAloud} canBookmark={bookTools !== undefined} kind={kind} onClose={() => { changeSettings({ tipsSeen: true }); setTipsOpen(false); }} />}
        </div>
    );
}

const NO_SPREAD: number[] = [];
const panelsOf = (page: ComicReaderPage) => page.panelsAddress;
const textOf = (page: ComicReaderPage) => page.textAddress;

function TurnButton({ side, next, unit, disabled, onTurn }: { side: TurnSide; next: boolean; unit: string; disabled: boolean; onTurn: (side: TurnSide) => void }) {
    return (
        <IconButton type="button" className="h-10 w-10 shrink-0 max-md:hidden" aria-label={`${next ? 'Next' : 'Previous'} ${unit}`} disabled={disabled} onClick={() => onTurn(side)}>
            {side === 'left' ? <LeftIcon /> : <RightIcon />}
        </IconButton>
    );
}
