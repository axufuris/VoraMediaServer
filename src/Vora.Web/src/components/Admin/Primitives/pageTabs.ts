import { createContext } from 'react';
import type { AdminTab } from '../Shell/adminTabPages';

export interface PageTabs {
    title: string;
    tabs: AdminTab[];
    active: string;
    onChange: (key: string) => void;
}

export const PageTabsContext = createContext<PageTabs | null>(null);
