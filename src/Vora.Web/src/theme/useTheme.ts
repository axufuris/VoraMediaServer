import { createContext, useContext } from 'react';
import type { ThemeManifest } from './types';

export interface ThemeContextValue {
    active: ThemeManifest;
    setActive: (id: string, revision?: string | null) => Promise<boolean>;
}

export const ThemeContext = createContext<ThemeContextValue | null>(null);

export function useTheme(): ThemeContextValue {
    const ctx = useContext(ThemeContext);
    if (!ctx) {
        throw new Error('useTheme must be used inside <ThemeProvider>');
    }
    return ctx;
}
