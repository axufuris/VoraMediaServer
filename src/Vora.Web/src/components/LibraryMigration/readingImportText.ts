import type { ImportedShelf, ReadingImport } from '../../api/Books/readingImportService';

const books = (count: number): string => `${count.toLocaleString()} ${count === 1 ? 'book' : 'books'}`;

export const SHELF_NAMES: Record<ImportedShelf, string> = {
    Read: 'read',
    Reading: 'reading now',
    ToRead: 'to read',
    NotFinished: 'not finished',
    Other: 'on another shelf',
};

export const readingImportLines = (result: ReadingImport): string[] => {
    const isDone = result.isSaved;
    const lines = [result.books === 1 && result.inLibrary === 1 ? 'The book in the file is in your library.' : `${result.inLibrary.toLocaleString()} of the ${books(result.books)} in the file ${result.inLibrary === 1 ? 'is' : 'are'} in your library.`];
    if (result.newlyRead > 0) lines.push(`${books(result.newlyRead)} ${isDone ? 'marked as read.' : 'will be marked as read.'}`);
    if (result.datesAdded > 0) lines.push(`${result.datesAdded.toLocaleString()} finished ${result.datesAdded === 1 ? 'date' : 'dates'} ${isDone ? 'added to your history.' : 'will be added to your history.'}`);
    if (result.started > 0) lines.push(`${books(result.started)} you are reading ${isDone ? 'added to your Continue rows.' : 'will be added to your Continue rows.'}`);
    if (result.ratingsAdded > 0) lines.push(`${result.ratingsAdded.toLocaleString()} ${result.ratingsAdded === 1 ? 'rating' : 'ratings'} ${isDone ? 'saved.' : 'will be saved.'}`);
    if (result.alreadyRead > 0) lines.push(`${books(result.alreadyRead)} ${result.alreadyRead === 1 ? 'was' : 'were'} already marked in Vora.`);
    if (result.ratingsKept > 0) lines.push(`${result.ratingsKept.toLocaleString()} ${result.ratingsKept === 1 ? 'rating stays' : 'ratings stay'} as ${result.ratingsKept === 1 ? 'it is' : 'they are'} in Vora.`);
    if (result.wantToReadAdded > 0) lines.push(`${books(result.wantToReadAdded)} from your to-read shelf ${isDone ? 'added to your watchlist.' : 'will be added to your watchlist.'}`);
    return lines;
};

export const changesSomething = (result: ReadingImport): boolean =>
    result.newlyRead + result.datesAdded + result.started + result.ratingsAdded + result.wantToReadAdded > 0;
