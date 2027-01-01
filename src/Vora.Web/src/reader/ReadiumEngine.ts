import {
    DecorationLayout, DecorationStyleType, EpubNavigator, EpubPreferences, TextAlignment,
    type Decoration, type EpubNavigatorListeners, type IEpubPreferences,
} from '@readium/navigator';
import { HttpFetcher, HttpResource, Locator, Manifest, Publication, type Fetcher, type Link } from '@readium/shared';
import { withPosition } from './bookMap';
import { findQuote, firstShownQuote, quoteOfElement, quoteOfRange, shortened } from './chapterText';
import { cleanChapter, parseChapter } from './cleanChapter';
import type { ReaderEngine, ReaderEngineFactory } from './ReaderEngine';
import { addReaderFont, FONT_FAMILIES } from './readerFonts';
import { DRAG_PX, LONG_PRESS_MS, watchMargins } from './marginTouch';
import { selectionOn } from './markColors';
import { fragmentOf, withoutFragment, type Arrival, type ReaderMark, type ReaderSelection, type ReadingLocator } from './readingTypes';

const PAGE_EMS = { narrow: 48, normal: 40, wide: 32 };
const TWO_PAGES_FROM_EMS = 68;
const ROOT_TEXT_PX = 16;
const CLOSE_MS = 1000;
const SETTLE_MS = 150;
const SELECTION_MS = 200;
const SCROLL_STEP = 0.9;

type ChapterRead = (href: string, worked: boolean) => void;
type FrameWindow = Window & typeof globalThis;

const unreadable = (): Document => document.implementation.createHTMLDocument('');

class CleanResource extends HttpResource {
    private readonly href: string;
    private readonly address: string;
    private readonly noteRead: ChapterRead;

    constructor(link: Link, address: string, noteRead: ChapterRead) {
        super(window.fetch.bind(window), link, address);
        this.href = link.href;
        this.address = address;
        this.noteRead = noteRead;
    }

    async readAsXML(): Promise<Document> {
        try {
            const response = await fetch(this.address);
            if (response.ok) {
                const chapter = cleanChapter(parseChapter(await response.text()));
                this.noteRead(this.href, true);
                return chapter;
            }
        } catch {
            // The server is away: the app is told when this chapter would be shown.
        }
        this.noteRead(this.href, false);
        return unreadable();
    }
}

class CleanFetcher extends HttpFetcher implements Fetcher {
    private readonly root: string;
    private readonly noteRead: ChapterRead;

    constructor(root: string, noteRead: ChapterRead) {
        super(undefined, root);
        this.root = root;
        this.noteRead = noteRead;
    }

    get(link: Link): HttpResource {
        return new CleanResource(link, link.toURL(this.root) ?? link.href, this.noteRead);
    }
}

const pause = (ms: number) => new Promise<void>(resolve => window.setTimeout(resolve, ms));

export const createReadiumEngine: ReaderEngineFactory = (container, book, firstLook, events): ReaderEngine => {
    const manifest = Manifest.deserialize(book.manifest);
    if (!manifest) throw new Error('The book could not be read');
    manifest.setSelfLink(`${book.base}manifest.json`);
    const failed = new Set<string>();
    const noteRead: ChapterRead = (href, worked) => void (worked ? failed.delete(withoutFragment(href)) : failed.add(withoutFragment(href)));
    const publication = new Publication({ manifest, fetcher: new CleanFetcher(book.base, noteRead) });
    const rightToLeft = book.manifest.metadata.readingProgression === 'rtl';
    const fixed = book.manifest.metadata.layout === 'fixed';

    const stage = document.createElement('div');
    stage.style.cssText = 'position:relative;height:100%;margin:0 auto;overflow:hidden';
    const page = document.createElement('div');
    page.style.cssText = 'position:relative;height:100%;width:100%;overflow:hidden';
    const frameStyle = document.createElement('style');
    frameStyle.textContent = '.readium-navigator-iframe { width: 100%; height: 100%; border: 0; }';
    stage.append(frameStyle, page);
    container.appendChild(stage);

    const chapters = new Map<string, Promise<Document | undefined>>();
    const prepared = new WeakSet<Window>();
    let look = firstLook;
    let navigator: EpubNavigator | undefined;
    let place: ReadingLocator | undefined;
    let pressed: { x: number; y: number; target: Element | undefined; dismissing: boolean; at: number; held: boolean; fromX: number; fromY: number; dragged: boolean; onLastPage: boolean } | undefined;
    let selecting = 0;
    let mouseDown = false;
    let toldSelection = '';
    let work: Promise<void> = Promise.resolve();
    let settling = 0;
    let arranging = false;
    let closed = false;
    let relaid = false;
    let relaidSpot = '';

    const run = <T>(task: () => Promise<T>): Promise<T> => {
        const result = work.then(task);
        work = result.then(() => undefined, () => undefined);
        return result;
    };

    const frames = (): HTMLIFrameElement[] => Array.from(page.querySelectorAll('iframe'));
    const shownFrame = (): HTMLIFrameElement | undefined =>
        frames().find(frame => frame.style.visibility !== 'hidden' && frame.contentDocument?.body);
    const viewOf = (frame: HTMLIFrameElement | undefined): FrameWindow | undefined =>
        (frame?.contentWindow as FrameWindow | null | undefined) ?? undefined;

    const verticalView = (): FrameWindow | undefined => {
        const view = viewOf(shownFrame());
        if (!view || fixed) return undefined;
        return view.getComputedStyle(view.document.body).writingMode.startsWith('vertical') ? view : undefined;
    };
    const scrollerOf = (view: FrameWindow): Element => view.document.scrollingElement ?? view.document.documentElement;
    const shownPart = (view: FrameWindow): { start: number; end: number } => {
        const scroller = scrollerOf(view);
        const down = look.layout === 'scroll' && !verticalView();
        const length = down ? scroller.scrollHeight : scroller.scrollWidth;
        const scrolled = Math.abs(down ? scroller.scrollTop : scroller.scrollLeft);
        // A turn past the last page nudges the page and lets it spring back: measure the page it rests on.
        const from = look.layout === 'pages' && !verticalView() && view.innerWidth
            ? Math.round(scrolled / view.innerWidth) * view.innerWidth
            : scrolled;
        return length ? { start: Math.min(1, from / length), end: (from + (down ? view.innerHeight : view.innerWidth) + 2) / length } : { start: 0, end: 1 };
    };

    const chapterOf = (href: string): Promise<Document | undefined> => {
        const name = withoutFragment(href);
        const known = chapters.get(name);
        if (known) return known;
        const link = publication.readingOrder.findWithHref(name);
        if (!link) return Promise.resolve(undefined);
        const reading = publication.get(link).readAsXML().catch((): undefined => undefined) as Promise<Document | undefined>;
        chapters.set(name, reading);
        if (chapters.size > 4) chapters.delete(chapters.keys().next().value ?? '');
        return reading;
    };

    const current = (): ReadingLocator | undefined => {
        const locator = navigator?.currentLocator.serialize() as ReadingLocator | undefined;
        if (!locator) return undefined;
        const view = viewOf(shownFrame());
        const progression = view && !fixed ? shownPart(view).start : locator.locations.progression;
        return withPosition(book, { href: withoutFragment(locator.href), type: locator.type, title: locator.title, locations: { progression } });
    };

    const notePlace = (): void => {
        const at = current();
        const view = viewOf(shownFrame());
        if (!at) return;
        if (failed.has(at.href)) return events.chapterFailed(at);
        const spot = `${at.href} ${(at.locations.progression ?? 0).toFixed(4)}`;
        if (relaid) {
            relaid = false;
            relaidSpot = spot;
        }
        if (spot === relaidSpot && place) return;
        relaidSpot = '';
        place = { ...at, text: view && !fixed ? firstShownQuote(view.document, view.innerWidth, view.innerHeight, rightToLeft) : undefined };
        events.moved(place, showsLastPage());
    };

    const showsLastPage = (): boolean => {
        const last = book.manifest.readingOrder[book.manifest.readingOrder.length - 1];
        if (fixed) return navigator?.viewport.readingOrder.includes(last.href) === true;
        const view = viewOf(shownFrame());
        return current()?.href === last.href && !!view && shownPart(view).end >= 1;
    };

    const hrefOf = (view: FrameWindow): string | undefined => fixed
        ? navigator?.viewport.readingOrder[navigator._cframes.findIndex(frame => frame?.window === view)]
        : current()?.href;

    const progressionOf = (view: FrameWindow, rect: DOMRect): number => {
        const down = rect.top / view.innerHeight;
        if (fixed) return down;
        const { start, end } = shownPart(view);
        if (verticalView()) return start + (end - start) * (1 - rect.right / view.innerWidth);
        if (look.layout === 'scroll') return start + (end - start) * down;
        const columns = Number(view.getComputedStyle(view.document.documentElement).columnCount) || 1;
        const across = Math.floor((rightToLeft ? view.innerWidth - rect.right : rect.left) / view.innerWidth * columns);
        return start + (end - start) * (across + down) / columns;
    };

    const selectionIn = (frame: HTMLIFrameElement): ReaderSelection | undefined => {
        const view = viewOf(frame);
        const selection = view?.getSelection();
        if (!view || !selection?.rangeCount || selection.isCollapsed) return undefined;
        const range = selection.getRangeAt(0);
        const rects = Array.from(range.getClientRects()).filter(rect => rect.width > 0 && rect.height > 0
            && rect.right > 0 && rect.left < view.innerWidth && rect.bottom > 0 && rect.top < view.innerHeight);
        const href = hrefOf(view);
        const text = shortened(selection.toString());
        const quote = quoteOfRange(view.document, range);
        if (!rects.length || !href || !text || !quote) return undefined;
        const left = Math.max(0, Math.min(...rects.map(rect => rect.left)));
        const top = Math.max(0, Math.min(...rects.map(rect => rect.top)));
        const right = Math.min(view.innerWidth, Math.max(...rects.map(rect => rect.right)));
        const bottom = Math.min(view.innerHeight, Math.max(...rects.map(rect => rect.bottom)));
        const outer = frame.getBoundingClientRect();
        const scale = view.innerWidth ? outer.width / view.innerWidth : 1;
        const progression = Math.max(0, Math.min(1, progressionOf(view, range.getClientRects()[0])));
        return {
            text,
            locator: { ...withPosition(book, { href, type: 'application/xhtml+xml', locations: { progression } }), text: quote },
            box: { left: outer.left + left * scale, top: outer.top + top * scale, width: (right - left) * scale, height: (bottom - top) * scale },
        };
    };

    const tellSelection = (): void => {
        if (closed || arranging || mouseDown) return;
        const selection = frames().filter(frame => frame.style.visibility !== 'hidden').map(selectionIn).find(found => found);
        const told = selection ? JSON.stringify(selection) : '';
        if (told === toldSelection) return;
        toldSelection = told;
        events.selected(selection);
    };

    const noteSelection = (): void => {
        window.clearTimeout(selecting);
        selecting = window.setTimeout(tellSelection, SELECTION_MS);
    };

    const hasSelection = (): boolean => frames().some(frame => viewOf(frame)?.getSelection()?.isCollapsed === false);
    const clearSelection = (): void => frames().forEach(frame => viewOf(frame)?.getSelection()?.removeAllRanges());

    const settle = (): void => {
        window.clearTimeout(settling);
        settling = window.setTimeout(() => {
            // A page pulled past the end of its chapter says it is at the chapter's start until it is back.
            const view = viewOf(shownFrame());
            if (!closed && !fixed && view && scrollerOf(view).getAttribute('style')?.includes('transform')) return settle();
            if (!closed && !arranging) notePlace();
            tellSelection();
        }, SETTLE_MS);
    };

    const openWebLink = (address: string): true => {
        if (/^https?:\/\//i.test(address)) events.linkOpened(address);
        return true;
    };

    const prepareFrame = (frame: HTMLIFrameElement): void => {
        const view = viewOf(frame);
        if (!view?.document.body || prepared.has(view) || view.location.href === 'about:blank') return;
        prepared.add(view);
        const linkStyle = view.document.createElement('style');
        linkStyle.textContent = '[data-vora-link] { color: var(--USER__linkColor); text-decoration: underline; cursor: pointer; }';
        view.document.head.appendChild(linkStyle);
        if (!fixed && !view.getComputedStyle(view.document.body).writingMode.startsWith('vertical')) view.document.documentElement.style.touchAction = 'pan-y pinch-zoom';
        void addReaderFont(view, look.font).catch(() => undefined);
        view.addEventListener('keydown', event => events.keyPressed(event));
        view.addEventListener('pointermove', event => { if (event.pointerType === 'mouse') events.pointerMoved(); });
        view.addEventListener('scroll', () => settle(), { passive: true });
        view.addEventListener('click', event => {
            const webLink = (event.target as Element).closest('[data-vora-link]')?.getAttribute('data-vora-link');
            if (!webLink) return;
            event.preventDefault();
            event.stopImmediatePropagation();
            openWebLink(webLink);
        }, true);
        view.document.addEventListener('selectionchange', noteSelection);
        const dragged = (): void => {
            if (!pressed || pressed.dragged || view.getSelection()?.isCollapsed === false) return;
            pressed.dragged = true;
            events.dragged();
        };
        view.addEventListener('pointermove', event => {
            if (!pressed || event.pointerType === 'mouse') return;
            const across = Math.abs(event.clientX - pressed.fromX);
            const down = Math.abs(event.clientY - pressed.fromY);
            if (Math.max(across, down) >= DRAG_PX && (look.layout === 'scroll' || across > down)) dragged();
        }, true);
        view.addEventListener('wheel', () => { if (look.layout === 'scroll') events.dragged(); }, { passive: true });
        const released = (event: PointerEvent): void => {
            mouseDown = false;
            if (pressed && event.pointerType !== 'mouse') pressed.held = Date.now() - pressed.at >= LONG_PRESS_MS;
            noteSelection();
            if (event.type !== 'pointerup' || event.pointerType === 'mouse' || !pressed?.dragged || !pressed.onLastPage) return;
            const across = event.clientX - pressed.fromX;
            if ((rightToLeft ? across : -across) > Math.abs(event.clientY - pressed.fromY)) events.swipedPastEnd();
        };
        view.addEventListener('pointerup', released, true);
        view.addEventListener('pointercancel', event => {
            if (look.layout === 'scroll' && pressed && Date.now() - pressed.at < LONG_PRESS_MS) dragged();
            released(event);
        }, true);
        view.addEventListener('pointerdown', event => {
            mouseDown = event.pointerType === 'mouse' && event.button === 0;
            const box = frame.getBoundingClientRect();
            const outer = container.getBoundingClientRect();
            const scale = view.innerWidth ? box.width / view.innerWidth : 1;
            pressed = {
                x: (box.left + event.clientX * scale - outer.left) / outer.width,
                y: (box.top + event.clientY * scale - outer.top) / outer.height,
                target: event.target as Element,
                dismissing: hasSelection(),
                at: Date.now(),
                held: false,
                fromX: event.clientX,
                fromY: event.clientY,
                dragged: false,
                onLastPage: look.layout === 'pages' && !fixed && showsLastPage(),
            };
        }, true);
    };

    const frameWatch = new MutationObserver(() => frames().forEach(frame => {
        if (frame.dataset.voraWatched) return;
        frame.dataset.voraWatched = 'true';
        frame.addEventListener('load', () => prepareFrame(frame));
        prepareFrame(frame);
    }));
    frameWatch.observe(page, { childList: true, subtree: true });

    const tapped = (): boolean => {
        if (pressed?.held) return true;
        if (pressed?.dismissing) {
            clearSelection();
            return true;
        }
        const elementIds: string[] = [];
        for (let node = pressed?.target; node; node = node.parentElement ?? undefined) if (node.id) elementIds.push(node.id);
        const box = container.getBoundingClientRect();
        if (pressed) events.tapped({ x: pressed.x, y: pressed.y, elementIds });
        else events.tapped({ x: 0.5, y: box.height ? 0.5 : 0, elementIds });
        return true;
    };

    const stopMargins = watchMargins(container, {
        scrolls: () => look.layout === 'scroll' && !fixed,
        hasSelection,
        clearSelection,
        tapped: (x, y) => events.tapped({ x, y, elementIds: [] }),
        swiped: side => events.swiped(side),
        scrolled: pixels => {
            events.dragged();
            const view = viewOf(shownFrame());
            if (!view) return;
            if (verticalView()) scrollerOf(view).scrollLeft -= pixels;
            else scrollerOf(view).scrollTop += pixels;
        },
    });

    const listeners: EpubNavigatorListeners = {
        frameLoaded: () => frames().forEach(prepareFrame),
        positionChanged: () => settle(),
        viewportChanged: () => undefined,
        timelineItemChanged: () => undefined,
        tap: tapped,
        click: tapped,
        zoom: () => undefined,
        miscPointer: () => { tapped(); },
        scroll: () => settle(),
        customEvent: () => undefined,
        handleLocator: locator => openWebLink(locator.href),
        textSelected: () => undefined,
        contentProtection: () => undefined,
        contextMenu: () => undefined,
        peripheral: () => undefined,
    };

    const columnsFor = (width: number): number =>
        look.layout === 'pages' && look.spreads && width >= TWO_PAGES_FROM_EMS * ROOT_TEXT_PX * look.textScale ? 2 : 1;

    const fitStage = (): number => {
        const style = getComputedStyle(container);
        const width = container.clientWidth - (parseFloat(style.paddingLeft) || 0) - (parseFloat(style.paddingRight) || 0);
        const columns = columnsFor(width);
        stage.style.maxWidth = fixed ? '' : `${Math.round(columns * PAGE_EMS[look.margins] * ROOT_TEXT_PX * look.textScale)}px`;
        return columns;
    };

    const preferences = (columns: number): IEpubPreferences => ({
        backgroundColor: look.colors.background,
        textColor: look.colors.text,
        linkColor: look.colors.link,
        visitedColor: look.colors.link,
        selectionBackgroundColor: selectionOn(look.colors.background).background,
        selectionTextColor: selectionOn(look.colors.background).text,
        fontFamily: FONT_FAMILIES[look.font],
        fontSize: look.textScale,
        fontWeight: look.bold ? 700 : null,
        lineHeight: look.lineHeight,
        wordSpacing: look.wordSpacing,
        textAlign: look.justify === null ? null : look.justify ? TextAlignment.justify : TextAlignment.start,
        hyphens: look.hyphens,
        scroll: look.layout === 'scroll',
        columnCount: columns,
        maximalLineLength: null,
    });

    const travel = (locator: ReadingLocator): Promise<boolean> => new Promise(resolve => {
        const target = Locator.deserialize(locator);
        if (!navigator || !target) return resolve(false);
        navigator.go(target, false, resolve);
    });

    const scrollVertical = (view: FrameWindow, locator: ReadingLocator): void => {
        const scroller = scrollerOf(view);
        const fragment = fragmentOf(locator.href) ?? locator.locations.fragments?.[0];
        const target = findQuote(view.document, locator.text) ?? (fragment ? view.document.getElementById(decodeURIComponent(fragment)) ?? undefined : undefined);
        if (target) scroller.scrollLeft += target.getBoundingClientRect().right - view.innerWidth;
        else scroller.scrollLeft = -(locator.locations.progression ?? 0) * scroller.scrollWidth;
    };

    const scrollToPart = (part: number): void => {
        const view = viewOf(shownFrame());
        if (!view) return;
        const scroller = scrollerOf(view);
        if (look.layout === 'scroll') scroller.scrollTop = part * scroller.scrollHeight;
        else scroller.scrollLeft = (rightToLeft ? -1 : 1) * Math.floor((part * scroller.scrollWidth + 2) / view.innerWidth) * view.innerWidth;
    };

    const arrive = async (locator: ReadingLocator): Promise<Arrival> => {
        const href = withoutFragment(locator.href);
        if (!book.manifest.readingOrder.some(link => link.href === href)) return 'missing';
        const quoted = !fixed && locator.text?.highlight ? findQuote((await chapterOf(href)) ?? unreadable(), locator.text) : undefined;
        const fragment = fragmentOf(locator.href) ?? locator.locations.fragments?.[0];
        const went = await travel({
            href,
            type: locator.type || 'application/xhtml+xml',
            locations: {
                progression: locator.locations.progression,
                position: quoted || fragment ? undefined : locator.locations.position,
                fragments: fragment && !quoted ? [fragment] : undefined,
            },
            text: quoted ? locator.text : undefined,
        });
        const vertical = verticalView();
        if (vertical) scrollVertical(vertical, quoted ? locator : { ...locator, text: undefined });
        else if (!quoted && !fragment && !fixed) scrollToPart(locator.locations.progression ?? 0);
        if (!went) return 'missing';
        return !fixed && locator.text?.highlight && !quoted ? 'near' : 'exact';
    };

    const arrange = async (): Promise<void> => {
        const keep = place ?? current();
        arranging = true;
        try {
            const columns = fitStage();
            await Promise.all(frames().map(frame => {
                const view = viewOf(frame);
                return view?.document.body ? addReaderFont(view, look.font).catch(() => undefined) : undefined;
            }));
            await navigator?.submitPreferences(new EpubPreferences(preferences(columns)));
            await pause(50);
            if (keep && !fixed) await arrive(keep);
            relaid = true;
        } finally {
            arranging = false;
        }
        settle();
    };

    let resizing = 0;
    let lastSize = '';
    const sizeWatch = new ResizeObserver(() => {
        const size = `${container.clientWidth}x${container.clientHeight}`;
        if (!navigator || size === lastSize || !container.clientWidth) return;
        const first = !lastSize;
        lastSize = size;
        if (first) return;
        arranging = true;
        window.clearTimeout(resizing);
        resizing = window.setTimeout(() => void run(arrange), SETTLE_MS);
    });

    const turn = (direction: 'goForward' | 'goBackward'): Promise<boolean> => run(async () => {
        clearSelection();
        const forward = direction === 'goForward';
        const view = verticalView() ?? (look.layout === 'scroll' && !fixed ? viewOf(shownFrame()) : undefined);
        if (view) {
            const scroller = scrollerOf(view);
            const vertical = verticalView() !== undefined;
            const before = vertical ? scroller.scrollLeft : scroller.scrollTop;
            if (vertical) scroller.scrollLeft += (forward ? -1 : 1) * view.innerWidth * SCROLL_STEP;
            else scroller.scrollTop += (forward ? 1 : -1) * view.innerHeight * SCROLL_STEP;
            if (Math.abs((vertical ? scroller.scrollLeft : scroller.scrollTop) - before) >= 1) {
                settle();
                return true;
            }
            const readingOrder = book.manifest.readingOrder;
            const chapter = readingOrder.findIndex(link => link.href === current()?.href) + (forward ? 1 : -1);
            if (!readingOrder[chapter]) return false;
            const moved = await travel({ href: readingOrder[chapter].href, type: 'application/xhtml+xml', locations: { progression: forward ? 0 : 1 } });
            const arrived = viewOf(shownFrame());
            if (arrived) {
                const next = scrollerOf(arrived);
                if (verticalView()) next.scrollLeft = forward ? 0 : -next.scrollWidth;
                else next.scrollTop = forward ? 0 : next.scrollHeight;
            }
            settle();
            return moved;
        }
        const moved = await new Promise<boolean>(resolve => navigator ? navigator[direction](false, resolve) : resolve(false));
        settle();
        return moved;
    });

    return {
        open: start => run(async () => {
            const columns = fitStage();
            lastSize = `${container.clientWidth}x${container.clientHeight}`;
            const positions = book.positions.map(p => Locator.deserialize(p)).filter((p): p is Locator => p !== undefined);
            navigator = new EpubNavigator(page, publication, listeners, positions, undefined, {
                preferences: preferences(columns),
                defaults: {},
                upgradeInsecureRequests: 'auto',
            });
            sizeWatch.observe(container);
            await navigator.load();
            const arrival = start ? await arrive(start) : 'exact';
            settle();
            return arrival;
        }),
        next: () => turn('goForward'),
        previous: () => turn('goBackward'),
        goTo: locator => run(async () => {
            clearSelection();
            const arrival = await arrive(locator);
            settle();
            return arrival;
        }),
        setLook: next => {
            look = next;
            return run(arrange);
        },
        setMarks: async (group, marks) => {
            const missing: string[] = [];
            const placed = await Promise.all(marks.map(async (mark: ReaderMark): Promise<Decoration | undefined> => {
                const chapter = await chapterOf(mark.locator.href);
                const fragment = fragmentOf(mark.locator.href) ?? mark.locator.locations.fragments?.[0];
                const element = fragment ? chapter?.getElementById(decodeURIComponent(fragment)) ?? undefined : undefined;
                const quoted = chapter && findQuote(chapter, mark.locator.text);
                const text = mark.locator.text?.highlight
                    ? (chapter && quoted ? quoteOfRange(chapter, quoted) : undefined)
                    : (chapter && element ? quoteOfElement(chapter, element) : undefined);
                const locator = Locator.deserialize({ href: withoutFragment(mark.locator.href), type: 'application/xhtml+xml', locations: { progression: mark.locator.locations.progression }, text });
                if (!text || !locator) {
                    missing.push(mark.id);
                    return undefined;
                }
                return {
                    id: mark.id,
                    locator,
                    style: {
                        type: mark.kind === 'underline' ? DecorationStyleType.Underline : DecorationStyleType.Highlight,
                        layout: DecorationLayout.Boxes,
                        tint: mark.color,
                        enforceContrast: false,
                    },
                };
            }));
            if (!closed) navigator?.applyDecorations(placed.filter((mark): mark is Decoration => mark !== undefined), group);
            return missing;
        },
        clearSelection,
        place: () => place,
        chapter: chapterOf,
        shows: (href, fragment) => {
            if (!current() || withoutFragment(href) !== current()?.href) return false;
            const view = viewOf(shownFrame());
            const rect = view?.document.getElementById(fragment)?.getClientRects()[0];
            return !!view && !!rect && rect.left >= -1 && rect.left < view.innerWidth && rect.bottom > 0 && rect.top < view.innerHeight;
        },
        hasReached: fragment => {
            const view = viewOf(shownFrame());
            const element = fixed ? undefined : view?.document.getElementById(fragment);
            if (!view || !element?.getClientRects().length) return undefined;
            const rect = element.getBoundingClientRect();
            if (verticalView()) return rect.right > 0;
            if (look.layout === 'scroll') return rect.top < view.innerHeight / 2;
            return rightToLeft ? rect.right > 1 : rect.left < view.innerWidth - 1;
        },
        close: async () => {
            closed = true;
            window.clearTimeout(settling);
            window.clearTimeout(selecting);
            window.clearTimeout(resizing);
            sizeWatch.disconnect();
            frameWatch.disconnect();
            await Promise.race([work, pause(CLOSE_MS)]);
            await Promise.race([navigator?.destroy(), pause(CLOSE_MS)]);
            stopMargins();
            stage.remove();
        },
    };
};
