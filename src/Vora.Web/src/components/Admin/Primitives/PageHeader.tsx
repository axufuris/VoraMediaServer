import { useContext } from 'react';
import { TabStrip } from '../../Client/Primitives/Tabs';
import { PageTabsContext, type PageTabs } from './pageTabs';

interface PageHeaderProps {
    title: string;
    description?: string;
    breadcrumb?: React.ReactNode;
    actions?: React.ReactNode;
    sticky?: boolean;
    tabs?: PageTabs;
    children?: React.ReactNode;
}

export default function PageHeader({ title, description, breadcrumb, actions, sticky = true, tabs, children }: PageHeaderProps) {
    const hostTabs = useContext(PageTabsContext);
    const pageTabs = tabs ?? hostTabs;
    return (
        <div
            className={`${sticky ? 'sticky top-0 z-20 max-md:static' : ''} vora-page-header`}
        >
            <div className={`px-8 pt-5 max-md:px-4 max-md:pt-4 ${pageTabs ? 'pb-3' : 'pb-5 max-md:pb-4'}`}>
                {breadcrumb && <div className="mb-2 text-xs text-[var(--vora-text-muted)]">{breadcrumb}</div>}
                <div className="flex items-start justify-between gap-6 max-md:flex-col max-md:items-stretch max-md:gap-3">
                    <div className="min-w-0">
                        <h1 className="text-2xl font-semibold text-[var(--vora-text-primary)] tracking-tight">{pageTabs?.title ?? title}</h1>
                        {description && <p className="mt-1 text-sm text-[var(--vora-text-secondary)] max-w-5xl">{description}</p>}
                    </div>
                    {actions && <div className="shrink-0 flex items-center gap-2 max-md:flex-wrap max-md:*:whitespace-nowrap">{actions}</div>}
                </div>
                {pageTabs && <TabStrip tabs={pageTabs.tabs} active={pageTabs.active} onChange={pageTabs.onChange} className="mt-4" />}
                {children && <div className="mt-4">{children}</div>}
            </div>
        </div>
    );
}
