import type { BookReadAlong } from '../../api/Books/readAlongService';

export const coverageWarning = (coverage: number | null | undefined): string =>
    `Read-along covers ${Math.round((coverage ?? 0) * 100)}% of this book. The audiobook may be a different edition.`;

export function readAlongText(state: BookReadAlong): string | null {
    switch (state.status) {
        case 'Ready':
            return state.mayBeAnotherEdition ? coverageWarning(state.coverage) : 'Read-along is ready.';
        case 'Waiting':
            return 'Read-along is waiting to be made.';
        case 'Making':
            return `Getting read-along ready: ${Math.round((state.progress ?? 0) * 100)}%`;
        case 'NoMatch':
            return "The words of this audiobook don't match the e-book, so there is no read-along.";
        case 'Failed':
            return state.error ?? "Read-along couldn't be made.";
        case 'NotMade':
            if (state.isOffForLibrary) return 'Read-along is off for this library.';
            return state.canBeMade ? "Read-along hasn't been made yet." : null;
    }
}
