import { fireEvent, render, screen } from '@testing-library/react';
import { AxiosError, AxiosHeaders, type AxiosResponse } from 'axios';
import { describe, expect, it, vi } from 'vitest';
import type { DictionaryEntry } from '../../api/Books/dictionaryService';
import { canLookUp } from '../../api/Books/dictionaryService';
import ReaderDictionaryPanel from './ReaderDictionaryPanel';

const entry: DictionaryEntry = {
    word: 'ran', url: 'https://example.com/ran', creditText: 'From here', creditUrl: 'https://example.com/licence',
    meanings: [
        { word: 'ran', partOfSpeech: 'Verb', language: 'English', definitions: [{ text: 'simple past of run' }] },
        { word: 'run', partOfSpeech: 'Verb', language: 'English', definitions: ['one', 'two', 'three', 'four'].map(text => ({ text, example: `like ${text}` })) },
    ],
};
const refusal = (status: number) => {
    const config = { headers: new AxiosHeaders() };
    return new AxiosError('no', undefined, config, undefined, { status, statusText: '', headers: {}, config, data: null } as AxiosResponse);
};

describe('ReaderDictionaryPanel', () => {
    it('shows the meanings, the root word and the credit', async () => {
        render(<ReaderDictionaryPanel word="ran" lookUp={vi.fn(async () => entry)} onClose={vi.fn()} />);
        expect(screen.getByRole('dialog')).toContainElement(document.activeElement as HTMLElement);
        expect(await screen.findByText('simple past of run')).toBeInTheDocument();
        expect(screen.getByRole('heading', { name: 'run · Verb · English' })).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'From here' })).toHaveAttribute('href', 'https://example.com/licence');
        expect(screen.queryByText('four')).not.toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Show all 4' }));
        expect(screen.getByText('four')).toBeInTheDocument();
    });

    it('tells a word nobody knows from a dictionary that is away', async () => {
        const lookUp = vi.fn().mockRejectedValueOnce(refusal(503)).mockRejectedValueOnce(refusal(404));
        vi.spyOn(console, 'error').mockImplementation(() => undefined);
        render(<ReaderDictionaryPanel word="zzqx" lookUp={lookUp} onClose={vi.fn()} />);
        fireEvent.click(await screen.findByRole('button', { name: 'Try again' }));
        expect(await screen.findByText("The dictionary doesn't have this word.")).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Try again' })).not.toBeInTheDocument();
    });

    it('offers only a word or a few', () => {
        expect(canLookUp(' “Whale,” ')).toBe(true);
        expect(canLookUp('by and by')).toBe(true);
        expect(canLookUp('Call me Ishmael, if you like')).toBe(false);
        expect(canLookUp('…')).toBe(false);
    });
});
