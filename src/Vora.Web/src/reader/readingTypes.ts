export interface ReadingQuote {
    before?: string;
    highlight?: string;
    after?: string;
}

export interface ReadingLocator {
    href: string;
    type: string;
    title?: string;
    locations: {
        progression?: number;
        totalProgression?: number;
        position?: number;
        fragments?: string[];
        cssSelector?: string;
    };
    text?: ReadingQuote;
}

export interface ReadingLink {
    href: string;
    type?: string;
    title?: string;
    properties?: { page?: 'left' | 'right' | 'center'; progression?: number };
    children?: ReadingLink[];
}

export interface ReadingManifest {
    metadata: {
        title: string;
        language?: string | string[];
        layout?: 'fixed' | 'reflowable';
        readingProgression?: 'ltr' | 'rtl';
    };
    links?: { href: string; rel?: string }[];
    readingOrder: ReadingLink[];
    toc?: ReadingLink[];
}

export interface SpokenPart {
    href: string;
    fragment: string;
    begin: number;
    end: number;
}

export interface ReadingBook {
    base: string;
    manifest: ReadingManifest;
    positions: ReadingLocator[];
    spoken: SpokenPart[];
    ownNarration?: { audio: string; parts: Promise<SpokenPart[]> };
}

export interface NarratedChapter {
    href: string;
    items: { fragment: string; begin: number; end: number }[];
}

export type ReaderFont = 'publisher' | 'literata' | 'sans' | 'opendyslexic';

export interface ReaderColors {
    background: string;
    text: string;
    link: string;
    highlight: string;
}

export interface ReaderLook {
    font: ReaderFont;
    textScale: number;
    bold: boolean;
    lineHeight: number | null;
    wordSpacing: number | null;
    margins: 'narrow' | 'normal' | 'wide';
    justify: boolean | null;
    hyphens: boolean | null;
    layout: 'pages' | 'scroll';
    spreads: boolean;
    colors: ReaderColors;
}

export interface ReaderMark {
    id: string;
    locator: ReadingLocator;
    kind: 'highlight' | 'underline';
    color: string;
}

export interface ReaderTap {
    x: number;
    y: number;
    elementIds: string[];
}

export interface ReaderSelection {
    text: string;
    locator: ReadingLocator;
    box: { left: number; top: number; width: number; height: number };
}

export type Arrival = 'exact' | 'near' | 'missing';

export const withoutFragment = (href: string): string => href.split('#')[0];
export const fragmentOf = (href: string): string | undefined => href.split('#')[1];
