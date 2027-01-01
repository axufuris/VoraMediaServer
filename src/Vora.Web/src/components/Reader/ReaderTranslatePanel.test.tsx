import { fireEvent, render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import ReaderTranslatePanel from './ReaderTranslatePanel';
import { languageToStartWith, type TranslationControls } from './useBookTranslation';

const options = {
    isAvailable: true, isSentToOpenAi: true, longestText: 1500,
    languages: [{ code: 'en', name: 'English' }, { code: 'fr', name: 'French' }, { code: 'pt-BR', name: 'Portuguese (Brazil)' }, { code: 'es', name: 'Spanish' }],
};
const show = (translate: TranslationControls['translate']) => render(<ReaderTranslatePanel text="The whale" bookLanguage="en" controls={{ options, translate }} onClose={vi.fn()} />);

describe('ReaderTranslatePanel', () => {
    beforeEach(() => {
        localStorage.clear();
        vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['fr-CA', 'en']);
    });

    it('translates into the language of the browser, then into the one picked, and remembers that one', async () => {
        const translate = vi.fn(async (_: string, to: string) => to === 'fr' ? 'La baleine' : 'La ballena');
        show(translate);
        expect(await screen.findByText('La baleine')).toHaveAttribute('lang', 'fr');
        expect(screen.getByText(/Only the words you selected are sent to OpenAI/)).toBeInTheDocument();

        fireEvent.change(screen.getByRole('combobox', { name: 'Translate into' }), { target: { value: 'es' } });

        expect(await screen.findByText('La ballena')).toBeInTheDocument();
        expect(translate.mock.calls).toEqual([['The whale', 'fr'], ['The whale', 'es']]);
        expect(languageToStartWith(options, 'en')).toBe('es');
    });

    it('can be tried again', async () => {
        vi.spyOn(console, 'error').mockImplementation(() => undefined);
        show(vi.fn().mockRejectedValueOnce(new Error('away')).mockResolvedValueOnce('La baleine'));
        fireEvent.click(await screen.findByRole('button', { name: 'Try again' }));
        expect(await screen.findByText('La baleine')).toBeInTheDocument();
    });

    it.each([
        [['en-GB'], 'en', 'es'],
        [['en-GB'], 'fr', 'en'],
        [['pt-PT'], undefined, 'pt-BR'],
        [['xx'], undefined, 'en'],
    ])('starts with a language that is not the book’s own: %s reading %s', (languages, book, expected) => {
        vi.spyOn(navigator, 'languages', 'get').mockReturnValue(languages);
        expect(languageToStartWith(options, book)).toBe(expected);
    });
});
