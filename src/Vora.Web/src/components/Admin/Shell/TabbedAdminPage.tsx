import type { ReactNode } from 'react';
import { PageTabsContext } from '../Primitives/pageTabs';
import type { TabPageKey } from './adminTabPages';
import { useAdminTabs } from './useAdminTabs';

interface TabbedAdminPageProps {
    page: TabPageKey;
    panels: Record<string, ReactNode>;
}

export default function TabbedAdminPage({ page, panels }: TabbedAdminPageProps) {
    const { active, tabs, redirect } = useAdminTabs(page);
    if (redirect) return redirect;
    return <PageTabsContext.Provider value={tabs}>{panels[active]}</PageTabsContext.Provider>;
}
