import { bookService, type BookDetails, type BookEdition } from '../../api/Books/bookService';
import { readAlongService, type CarriedPlace } from '../../api/Books/readAlongService';
import { isEbook } from '../../utils/bookProgress';
import { parseServerDate } from '../../utils/serverTime';

const WORTH_ASKING = 0.02;

const timeOf = (date: string | null | undefined): number => (date ? parseServerDate(date)?.getTime() : undefined) ?? 0;
const byLastUse = (one: BookEdition, other: BookEdition): number => timeOf(other.lastListenedAt) - timeOf(one.lastListenedAt);

export const readableAlong = (book: BookDetails): BookEdition[] =>
    book.otherEditions.filter(edition => edition.readAlong?.status === 'Ready').sort(byLastUse);

export async function placeElsewhere(book: BookDetails, serverId?: string): Promise<CarriedPlace | null> {
    if (book.isFinished) return null;
    const newest = book.otherEditions
        .filter(edition => edition.format !== book.format && edition.readAlong?.status !== 'NoMatch' && timeOf(edition.lastListenedAt) > timeOf(book.state.lastListenedAt))
        .sort(byLastUse)[0];
    if (!newest) return null;
    try {
        const place = await readAlongService.placeFrom(book.id, newest.id, serverId);
        if (isEbook(book) && !book.opensAsPages && !place.locator) return null;
        return Math.abs(place.progress - book.state.progress) > WORTH_ASKING ? place : null;
    } catch {
        return null;
    }
}

export function placeQuestion(book: BookDetails, place: CarriedPlace) {
    const at = `${place.isExact ? '' : 'about '}${Math.round(place.progress * 100)}%`;
    return {
        title: isEbook(book) ? 'Keep reading from where you listened?' : 'Keep listening from where you read?',
        message: `That is ${at} of the way through this ${isEbook(book) ? 'book' : 'audiobook'}.`,
        confirmText: 'Go there',
        cancelText: 'Stay here',
    };
}

export async function narrationOf(book: BookDetails, wantedId: string | undefined, serverId?: string) {
    const ready = readableAlong(book);
    const edition = ready.find(other => other.id === wantedId) ?? ready[0];
    if (!edition) return undefined;
    const state = await bookService.getState(edition.id, serverId).catch(() => undefined);
    return {
        audiobook: { id: edition.id, title: edition.title, authors: book.authors, coverUrl: edition.coverUrl },
        savedSeconds: state && !state.isFinished && state.positionSeconds > 0 ? state.positionSeconds : undefined,
    };
}
