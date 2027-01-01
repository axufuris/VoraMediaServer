import type { ComicPage } from '../../api/Comics/comicService';
import type { ComicReaderPage } from '../ComicReader/comicPages';

export const toReaderPages = (pages: ComicPage[]): ComicReaderPage[] => pages.map(page => ({
    index: page.index,
    address: page.largeUrl,
    thumbnailAddress: page.smallUrl,
    width: page.width,
    height: page.height,
    isDoublePage: page.isDoublePage,
    isCredits: page.isCredits,
    panelsAddress: page.panelsUrl ?? undefined,
    textAddress: page.textUrl ?? undefined,
}));
