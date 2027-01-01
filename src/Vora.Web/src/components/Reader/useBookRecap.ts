import { useMemo } from 'react';
import { recapService, type BookRecap } from '../../api/Books/recapService';
import { useWrittenFromBook, type WrittenControls } from './useWrittenFromBook';

export interface RecapControls extends WrittenControls<BookRecap> {
    bookId: string;
    serverId?: string;
}

export function useBookRecap(bookId: string, serverId?: string): RecapControls | undefined {
    const controls = useWrittenFromBook(recapService.get, recapService.make, bookId, serverId);
    return useMemo(() => (controls.written?.isAvailable ? { ...controls, bookId, serverId } : undefined), [bookId, controls, serverId]);
}
