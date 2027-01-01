import type { Arrival, ReaderLook, ReaderMark, ReaderSelection, ReaderTap, ReadingBook, ReadingLocator } from './readingTypes';

export interface ReaderEngineEvents {
    moved(locator: ReadingLocator, atEnd: boolean): void;
    tapped(tap: ReaderTap): void;
    dragged(): void;
    swiped(side: 'left' | 'right'): void;
    swipedPastEnd(): void;
    selected(selection: ReaderSelection | undefined): void;
    chapterFailed(place: ReadingLocator): void;
    linkOpened(address: string): void;
    keyPressed(event: KeyboardEvent): void;
    pointerMoved(): void;
}

export interface ReaderEngine {
    open(place?: ReadingLocator): Promise<Arrival>;
    next(): Promise<boolean>;
    previous(): Promise<boolean>;
    goTo(locator: ReadingLocator): Promise<Arrival>;
    setLook(look: ReaderLook): Promise<void>;
    setMarks(group: string, marks: ReaderMark[]): Promise<string[]>;
    clearSelection(): void;
    place(): ReadingLocator | undefined;
    chapter(href: string): Promise<Document | undefined>;
    shows(href: string, fragment: string): boolean;
    hasReached(fragment: string): boolean | undefined;
    close(): Promise<void>;
}

export type ReaderEngineFactory = (
    container: HTMLElement,
    book: ReadingBook,
    look: ReaderLook,
    events: ReaderEngineEvents,
) => ReaderEngine;
