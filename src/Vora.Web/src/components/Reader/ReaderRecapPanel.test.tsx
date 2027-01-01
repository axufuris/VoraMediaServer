import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { BookRecap } from '../../api/Books/recapService';
import ReaderRecapPanel from './ReaderRecapPanel';
import { useBookRecap } from './useBookRecap';

const mocks = vi.hoisted(() => ({ get: vi.fn(), make: vi.fn(), setOn: vi.fn() }));
vi.mock('../../api/Books/recapService', () => ({ recapService: mocks }));

const recap = (changes: Partial<BookRecap> = {}): BookRecap => ({
    isAvailable: true, isOn: true, isSentToOpenAi: true, state: 'None', done: 0, readTo: 0.4, hasReadOn: false, recap: [], people: [], ...changes,
});
const written = recap({ state: 'Ready', recap: ['The lamp went out.'], people: [{ name: 'Mara', about: 'Keeps the lighthouse.' }] });

function Panel() {
    const controls = useBookRecap('b1');
    return controls ? <ReaderRecapPanel controls={controls} onClose={vi.fn()} /> : <p>Nothing</p>;
}
const settle = (ms = 0) => act(async () => { await vi.advanceTimersByTimeAsync(ms); });

describe('ReaderRecapPanel', () => {
    beforeEach(() => vi.useFakeTimers());
    afterEach(() => { vi.useRealTimers(); vi.resetAllMocks(); });

    it('offers nothing when the server has recaps off', async () => {
        mocks.get.mockResolvedValue(recap({ isAvailable: false }));
        render(<Panel />);
        await settle();
        await settle();
        expect(screen.getByText('Nothing')).toBeInTheDocument();
    });

    it('says what is sent before the profile turns recaps on, then writes one', async () => {
        mocks.get.mockResolvedValue(recap({ isOn: false }));
        mocks.make.mockResolvedValue(recap({ state: 'Making', done: 0.5 }));
        render(<Panel />);
        await settle();
        await settle();
        expect(screen.getByText(/sends the text you have read in a book to OpenAI/)).toBeInTheDocument();
        expect(mocks.setOn).not.toHaveBeenCalled();

        fireEvent.click(screen.getByRole('button', { name: 'Turn on and write a recap' }));
        await settle();
        expect(mocks.setOn).toHaveBeenCalledWith(true, undefined);
        expect(screen.getByRole('progressbar')).toHaveAttribute('aria-valuenow', '50');

        mocks.get.mockResolvedValue(written);
        await settle(2000);
        expect(screen.getByText('The lamp went out.')).toBeInTheDocument();
        expect(screen.getByText('Mara')).toBeInTheDocument();
        expect(screen.getByText('Up to 40%')).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Bring it up to date' })).not.toBeInTheDocument();
    });

    it('offers a new recap after reading on', async () => {
        mocks.get.mockResolvedValueOnce(written).mockResolvedValue({ ...written, hasReadOn: true });
        const unreachable = recap({ state: 'Failed', problem: "The AI can't be reached right now." });
        mocks.make.mockImplementation(async () => { mocks.get.mockResolvedValue(unreachable); return unreachable; });
        render(<Panel />);
        await settle();
        await settle();
        fireEvent.click(screen.getByRole('button', { name: 'Bring it up to date' }));
        await settle();
        expect(screen.getByText("The AI can't be reached right now.")).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Try again' })).toBeInTheDocument();
    });

    it('turns recaps off again', async () => {
        mocks.get.mockResolvedValue(written);
        mocks.setOn.mockImplementation(async () => { mocks.get.mockResolvedValue(recap({ isOn: false })); });
        render(<Panel />);
        await settle();
        await settle();
        fireEvent.click(screen.getByRole('button', { name: 'Turn recaps off' }));
        await settle();
        expect(mocks.setOn).toHaveBeenCalledWith(false, undefined);
        expect(screen.getByRole('button', { name: 'Turn on and write a recap' })).toBeInTheDocument();
    });
});
