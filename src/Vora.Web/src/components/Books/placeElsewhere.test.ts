import type { BookDetails, BookEdition } from '../../api/Books/bookService';
import { placeElsewhere, readableAlong } from './placeElsewhere';

const mocks = vi.hoisted(() => ({ placeFrom: vi.fn() }));
vi.mock('../../api/Books/readAlongService', () => ({ readAlongService: { placeFrom: mocks.placeFrom } }));

const edition = (id: string, minute: number, status: string): BookEdition =>
    ({ id, format: 'Audiobook', title: id, lengthSeconds: 10, isAbridged: false, progress: 0, lastListenedAt: `2026-12-31T10:${minute}:00Z`, readAlong: { status } }) as BookEdition;
const book = (editions: BookEdition[], isFinished = false) =>
    ({ id: 'text', format: 'EBook', isFinished, state: { progress: 0.2, lastListenedAt: '2026-12-31T10:20:00Z' }, otherEditions: editions }) as BookDetails;

describe('placeElsewhere', () => {
    beforeEach(() => mocks.placeFrom.mockReset().mockResolvedValue({ locator: '{}', progress: 0.5, isExact: true }));

    it('offers the place of the edition used last, when it was used after this one', async () => {
        expect(await placeElsewhere(book([edition('older', 30, 'Ready'), edition('newer', 40, 'Ready')]))).toMatchObject({ progress: 0.5 });
        expect(mocks.placeFrom).toHaveBeenCalledWith('text', 'newer', undefined);
    });

    it('offers nothing for an older place, another book, a finished book or the same place', async () => {
        expect(await placeElsewhere(book([edition('a', 10, 'Ready')]))).toBeNull();
        expect(await placeElsewhere(book([edition('a', 30, 'NoMatch')]))).toBeNull();
        expect(await placeElsewhere(book([edition('a', 30, 'Ready')], true))).toBeNull();
        expect(mocks.placeFrom).not.toHaveBeenCalled();
        mocks.placeFrom.mockResolvedValue({ locator: '{}', progress: 0.21, isExact: true });
        expect(await placeElsewhere(book([edition('a', 30, 'Ready')]))).toBeNull();
    });

    it('lists only the editions whose timings are ready', () => {
        expect(readableAlong(book([edition('a', 10, 'Making'), edition('b', 10, 'Ready')])).map(other => other.id)).toEqual(['b']);
    });
});
