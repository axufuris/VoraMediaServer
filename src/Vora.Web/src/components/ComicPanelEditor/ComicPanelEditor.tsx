import { useEffect, useRef, useState } from 'react';
import { topModalCard } from '../../hooks/useModalEscape';
import { useFocusReturn, useFocusTrap } from '../../hooks/useModalFocus';
import { useLatestCallback } from '../../hooks/useLatestCallback';
import { useDialog } from '../../dialogs';
import Button from '../Client/Primitives/Button';
import IconButton from '../Client/Primitives/IconButton';
import ComicPageStrip from '../ComicReader/ComicPageStrip';
import { LeftIcon, RightIcon } from '../ComicReader/ComicReaderIcons';
import { sizeOf, type ComicReaderPage, type PageSizes } from '../ComicReader/comicPages';
import type { ComicPanel } from '../ComicReader/guidedView';
import PanelCanvas from './PanelCanvas';
import PanelList from './PanelList';
import { MOST_PANELS, moved, reordered, resized, splitInTwo } from './panelBoxes';
import { useSaving, type SavingState } from './useSaving';

interface ComicPanelEditorProps {
    title: string;
    pages: ComicReaderPage[];
    startPage?: number;
    rightToLeft: boolean;
    loadPanels: (page: ComicReaderPage) => Promise<ComicPanel[]>;
    savePanels: (page: number, panels: ComicPanel[]) => Promise<void>;
    resetPanels: (page: number) => Promise<ComicPanel[]>;
    saveCredits: (page: number, isCredits: boolean) => Promise<void>;
    onPageFailed?: (page: number) => void;
    onClose: () => void;
}

interface Draft {
    panels: ComicPanel[];
    past: ComicPanel[][];
}

const NEW_PANEL: ComicPanel = { left: 0.25, top: 0.35, width: 0.5, height: 0.3 };
const NUDGE = 0.005;
const MOST_UNDO = 50;
const NONE: ComicPanel[] = [];
const SAVING: Record<SavingState, string> = { idle: '', saving: 'Saving…', saved: 'Saved', failed: "Couldn't save" };
const ARROWS: Partial<Record<string, { x: number; y: number }>> = { ArrowLeft: { x: -NUDGE, y: 0 }, ArrowRight: { x: NUDGE, y: 0 }, ArrowUp: { x: 0, y: -NUDGE }, ArrowDown: { x: 0, y: NUDGE } };

export default function ComicPanelEditor({ title, pages, startPage = 0, rightToLeft, loadPanels, savePanels, resetPanels, saveCredits, onPageFailed, onClose }: ComicPanelEditorProps) {
    const rootRef = useRef<HTMLDivElement>(null);
    const dialog = useDialog();
    const [at, setAt] = useState(() => Math.max(0, pages.findIndex(page => page.index === startPage)));
    const [drafts, setDrafts] = useState<Record<number, Draft>>({});
    const [credits, setCredits] = useState<Record<number, boolean>>({});
    const [failedPage, setFailedPage] = useState<number | null>(null);
    const [attempt, setAttempt] = useState(0);
    const [resetting, setResetting] = useState<number | null>(null);
    const [selected, setSelected] = useState<number | null>(null);
    const [measured, setMeasured] = useState<PageSizes>({});
    const saving = useSaving();
    useFocusTrap(rootRef, true);
    useFocusReturn(true);
    useEffect(() => { rootRef.current?.focus({ preventScroll: true }); }, []);

    const page = pages[at];
    const draft = resetting === at ? undefined : drafts[at];
    const panels = draft?.panels ?? NONE;
    const isLoaded = draft !== undefined;
    const isFound = drafts[at] !== undefined;
    const isFull = panels.length >= MOST_PANELS;

    const load = useLatestCallback((which: number, isCurrent: () => boolean) => {
        setFailedPage(null);
        loadPanels(pages[which])
            .then(found => { if (isCurrent()) setDrafts(before => before[which] ? before : { ...before, [which]: { panels: found, past: [] } }); })
            .catch(error => {
                console.warn('Failed to load the panels', error);
                if (isCurrent()) setFailedPage(which);
            });
    });
    useEffect(() => {
        if (isFound) return;
        let current = true;
        load(at, () => current);
        return () => { current = false; };
    }, [at, attempt, isFound, load]);

    const put = (next: ComicPanel[], past: ComicPanel[][]) => {
        setDrafts(before => ({ ...before, [at]: { panels: next, past } }));
        const index = page.index;
        void saving.save(`panels ${index}`, () => savePanels(index, next));
    };
    const change = (next: ComicPanel[], select: number | null = selected) => {
        if (!draft) return;
        put(next, [...draft.past, panels].slice(-MOST_UNDO));
        setSelected(select);
    };
    const replace = (which: number, panel: ComicPanel) => change(panels.map((each, i) => i === which ? panel : each), which);
    const add = (panel: ComicPanel) => { if (!isFull) change([...panels, panel], panels.length); };
    const remove = (which: number) => change(panels.filter((_, i) => i !== which), null);
    const order = (from: number, to: number) => change(reordered(panels, from, to), to);
    const split = (way: 'sideBySide' | 'stacked') => {
        if (selected !== null && !isFull) change(panels.flatMap((panel, i) => i === selected ? splitInTwo(panel, way, rightToLeft) : [panel]));
    };
    const undo = () => {
        const last = draft?.past.at(-1);
        if (!draft || !last) return;
        put(last, draft.past.slice(0, -1));
        setSelected(null);
    };
    const reset = () => {
        const which = at;
        const index = page.index;
        setSelected(null);
        setResetting(which);
        void saving.save(`panels ${index}`, async () => {
            const found = await resetPanels(index);
            setDrafts(before => ({ ...before, [which]: { panels: found, past: before[which] ? [...before[which].past, before[which].panels].slice(-MOST_UNDO) : [] } }));
        }).then(() => setResetting(null));
    };
    const markCredits = (isCredits: boolean) => {
        const index = page.index;
        setCredits(before => ({ ...before, [at]: isCredits }));
        void saving.save(`credits ${index}`, () => saveCredits(index, isCredits));
    };
    const goTo = (target: number) => {
        if (target < 0 || target >= pages.length) return;
        setSelected(null);
        setAt(target);
    };
    const close = async () => {
        if (await saving.settle() || await dialog.confirm({ title: 'Leave without saving?', message: "The last changes couldn't be saved.", confirmText: 'Leave', cancelText: 'Stay', tone: 'danger' })) onClose();
    };

    const onKeyDown = useLatestCallback((event: KeyboardEvent) => {
        if (topModalCard()) return;
        const act = (work: () => void) => {
            event.preventDefault();
            event.stopPropagation();
            work();
        };
        if ((event.ctrlKey || event.metaKey) && !event.altKey && event.key.toLowerCase() === 'z') return act(undo);
        if (event.altKey || event.ctrlKey || event.metaKey) return;
        const arrow = ARROWS[event.key];
        if (arrow && selected !== null) return act(() => replace(selected, event.shiftKey ? resized(panels[selected], 'se', arrow) : moved(panels[selected], arrow)));
        switch (event.key) {
            case 'Escape': return act(() => selected === null ? void close() : setSelected(null));
            case 'Delete':
            case 'Backspace': return selected === null ? undefined : act(() => remove(selected));
            case 'ArrowLeft': return act(() => goTo(at + (rightToLeft ? 1 : -1)));
            case 'ArrowRight': return act(() => goTo(at + (rightToLeft ? -1 : 1)));
            case 'PageUp': return act(() => goTo(at - 1));
            case 'PageDown': return act(() => goTo(at + 1));
        }
    });
    useEffect(() => {
        window.addEventListener('keydown', onKeyDown, true);
        return () => window.removeEventListener('keydown', onKeyDown, true);
    }, [onKeyDown]);

    const onPage = failedPage === at ? 'Panels not loaded' : !isLoaded ? 'Finding the panels…' : panels.length === 1 ? '1 panel' : `${panels.length} panels`;
    return (
        <div ref={rootRef} data-vora-client="" role="region" aria-label={`Panels of ${title}`} tabIndex={-1} className="fixed inset-0 z-[200] flex flex-col bg-[var(--vora-bg-canvas)] text-[var(--vora-text-primary)] outline-none!">
            <header className="flex h-14 shrink-0 items-center gap-3 border-b border-[var(--vora-border-subtle)] bg-[var(--vora-bg-raised)] px-4 max-md:px-2">
                <div className="min-w-0 flex-1">
                    <h1 className="m-0 truncate text-sm font-semibold">Edit panels · {title}</h1>
                    <p role="status" className="m-0 truncate text-xs text-[var(--vora-text-muted)]">Page {page.index + 1} of {pages.length} · {onPage}</p>
                </div>
                <p role={saving.state === 'failed' ? 'alert' : 'status'} className={`m-0 text-sm ${saving.state === 'failed' ? 'text-[var(--vora-danger-text)]' : 'text-[var(--vora-text-muted)]'}`}>{SAVING[saving.state]}</p>
                {saving.state === 'failed' && <Button type="button" size="sm" onClick={saving.retry}>Try again</Button>}
                <Button type="button" size="sm" disabled={!draft?.past.length} onClick={undo}>Undo</Button>
                <Button type="button" size="sm" variant="primary" onClick={() => void close()}>Done</Button>
            </header>

            <div className="flex min-h-0 flex-1 max-md:flex-col">
                <main className="relative min-h-0 min-w-0 flex-1">
                    <PanelCanvas
                        page={page} size={sizeOf(pages, at, measured)} panels={panels} selected={selected} canDraw={isLoaded && !isFull}
                        onSelect={setSelected} onChange={replace} onDraw={add} onMeasured={size => setMeasured(before => ({ ...before, [at]: size }))} onFailed={onPageFailed}
                    />
                    {failedPage === at && (
                        <div role="alert" className="absolute inset-x-4 top-4 mx-auto flex max-w-md items-center justify-between gap-3 rounded-lg border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-raised)] p-3 text-sm">
                            Couldn't load the panels of this page.
                            <Button type="button" size="sm" onClick={() => setAttempt(count => count + 1)}>Try again</Button>
                        </div>
                    )}
                </main>
                <aside aria-label="Panels" className="w-80 shrink-0 overflow-y-auto border-l border-[var(--vora-border-subtle)] bg-[var(--vora-bg-raised)] max-md:h-[38%] max-md:w-full max-md:border-l-0 max-md:border-t">
                    <PanelList
                        count={panels.length} loading={!isLoaded && failedPage !== at} full={isFull} selected={selected} isCredits={credits[at] ?? page.isCredits ?? false}
                        onSelect={setSelected} onOrder={order} onRemove={remove} onAdd={() => add(NEW_PANEL)} onSplit={split} onClear={() => change(NONE, null)} onReset={reset} onCredits={markCredits}
                    />
                </aside>
            </div>

            <footer className="flex shrink-0 items-center gap-2 border-t border-[var(--vora-border-subtle)] bg-[var(--vora-bg-raised)] px-4 pb-[env(safe-area-inset-bottom)] max-md:px-2">
                <PageButton next={rightToLeft} disabled={rightToLeft ? at === pages.length - 1 : at === 0} onClick={() => goTo(at + (rightToLeft ? 1 : -1))} />
                <ComicPageStrip pages={pages} measured={measured} current={[at]} rightToLeft={rightToLeft} onPick={goTo} />
                <PageButton right next={!rightToLeft} disabled={rightToLeft ? at === 0 : at === pages.length - 1} onClick={() => goTo(at + (rightToLeft ? -1 : 1))} />
            </footer>
        </div>
    );
}

function PageButton({ right, next, disabled, onClick }: { right?: boolean; next: boolean; disabled: boolean; onClick: () => void }) {
    return <IconButton type="button" className="h-10 w-10 shrink-0" aria-label={next ? 'Next page' : 'Previous page'} disabled={disabled} onClick={onClick}>{right ? <RightIcon /> : <LeftIcon />}</IconButton>;
}
