import { useEffect, useMemo, useState } from 'react';
import { translationService, type TranslationOptions } from '../../api/Books/translationService';

export interface TranslationControls {
    options: TranslationOptions;
    translate: (text: string, to: string) => Promise<string>;
}

const LANGUAGE_KEY = 'reader_translate_to';

const baseOf = (code: string) => code.toLowerCase().split('-')[0];

export function languageToStartWith(options: TranslationOptions, bookLanguage?: string): string {
    const known = (code: string) => options.languages.find(language => language.code.toLowerCase() === code.toLowerCase())
        ?? options.languages.find(language => baseOf(language.code) === baseOf(code));
    const book = bookLanguage ? baseOf(bookLanguage) : undefined;
    const wanted = [...navigator.languages, 'en', 'es'].filter(code => baseOf(code) !== book);
    return [savedLanguage() ?? '', ...wanted].map(code => known(code)?.code).find(Boolean) ?? options.languages[0].code;
}

function savedLanguage(): string | null {
    try {
        return localStorage.getItem(LANGUAGE_KEY);
    } catch {
        return null;
    }
}

export function keepLanguage(code: string) {
    try {
        localStorage.setItem(LANGUAGE_KEY, code);
    } catch { /* storage is full or blocked, so the choice lasts until the panel closes */ }
}

export function useBookTranslation(bookId: string, serverId?: string): TranslationControls | undefined {
    const [options, setOptions] = useState<TranslationOptions | null>(null);

    useEffect(() => {
        let current = true;
        translationService.getOptions(serverId)
            .then(found => { if (current) setOptions(found); })
            .catch((error: Error) => { if (current) console.warn('Whether words can be translated could not be asked for', error); });
        return () => { current = false; };
    }, [serverId]);

    return useMemo(() => options?.isAvailable && options.languages.length > 0
        ? { options, translate: (text: string, to: string) => translationService.translate(bookId, text, to, serverId) }
        : undefined, [bookId, options, serverId]);
}
