import { useMemo, type ReactElement } from 'react';
import { Navigate, useNavigate, useParams } from 'react-router-dom';
import type { PageTabs } from '../Primitives/pageTabs';
import { TAB_PAGES, tabPath, type AdminTabPage, type TabPageKey } from './adminTabPages';

interface AdminTabs {
    active: string;
    tabs: PageTabs;
    redirect: ReactElement | null;
}

/** Reads the open tab from the address. Render `redirect` when it is set: the address names no tab of the page. */
export function useAdminTabs(pageKey: TabPageKey): AdminTabs {
    const { serverId, tab } = useParams<{ serverId?: string; tab?: string }>();
    const navigate = useNavigate();
    const page: AdminTabPage = TAB_PAGES[pageKey];
    const first = page.tabs[0].key;
    const active = tab ?? first;
    const isKnown = page.tabs.some(t => t.key === active);
    const tabs = useMemo<PageTabs>(() => ({
        title: page.title,
        tabs: page.tabs,
        active,
        onChange: key => navigate(tabPath(page, key, serverId)),
    }), [page, active, navigate, serverId]);

    return { active, tabs, redirect: tab === first || !isKnown ? <Navigate to={tabPath(page, first, serverId)} replace /> : null };
}
