import type { ReadingRequestOutcome, ReadingType } from '../../api/Discovery/readingRequestService';

export const READING_TYPE_NAMES: Record<ReadingType, { one: string; plural: string }> = {
    EBook: { one: 'e-book', plural: 'E-books' },
    Audiobook: { one: 'audiobook', plural: 'Audiobooks' },
    Comic: { one: 'comic', plural: 'Comics' },
};

export function requestOutcomeText(title: string, { requestStatus }: ReadingRequestOutcome): string {
    switch (requestStatus) {
        case 'Pending': return `“${title}” is requested and waiting for an administrator.`;
        case 'Available': return `“${title}” is already in the library.`;
        case 'Denied': return `“${title}” can’t be requested.`;
        default: return `“${title}” is requested. It shows up in the library once it has been downloaded.`;
    }
}
