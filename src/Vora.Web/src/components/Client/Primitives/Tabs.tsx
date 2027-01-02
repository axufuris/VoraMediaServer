import { useLayoutEffect, useRef, type ReactNode } from 'react';
import ScrollStrip from './ScrollStrip';

export interface TabDefinition<TKey extends string> {
    key: TKey;
    label: ReactNode;
    icon?: ReactNode;
    badge?: ReactNode;
}

interface TabStripProps<TKey extends string> {
    tabs: TabDefinition<TKey>[];
    active: TKey;
    onChange: (key: TKey) => void;
    size?: 'sm' | 'md';
    /** A strip wraps where the screen is wide and scrolls on a phone, unless this says which. */
    wraps?: boolean;
    className?: string;
}

interface TabsProps<TKey extends string> extends TabStripProps<TKey> {
    // Page-level controls that belong beside the tabs rather than in the page
    // header — they sit flush right on the same line.
    actions?: ReactNode;
}

export function TabStrip<TKey extends string>({ tabs, active, onChange, size = 'md', wraps, className }: TabStripProps<TKey>) {
    const listRef = useRef<HTMLDivElement>(null);
    useLayoutEffect(() => {
        const list = listRef.current;
        const tab = list?.querySelector<HTMLElement>('[aria-selected="true"]');
        if (!list || !tab || list.scrollWidth <= list.clientWidth) return;
        const listBox = list.getBoundingClientRect();
        const tabBox = tab.getBoundingClientRect();
        list.scrollLeft += tabBox.left - listBox.left - (listBox.width - tabBox.width) / 2;
    }, [active, tabs.length]);

    // A mouse can't swipe to the tabs past the edge, so they go on a second line. A phone swipes.
    return (
        <ScrollStrip ref={listRef} role="tablist" data-size={size} boxClassName={className} className={`vora-tab-list ${wraps === undefined ? 'md:flex-wrap' : wraps ? 'flex-wrap' : ''}`}>
            {tabs.map(tab => (
                <button
                    key={tab.key}
                    type="button"
                    role="tab"
                    aria-selected={tab.key === active}
                    onClick={() => onChange(tab.key)}
                    className="vora-tab vora-focus-fill"
                >
                    {tab.icon}
                    {tab.label}
                    {tab.badge}
                </button>
            ))}
        </ScrollStrip>
    );
}

export default function Tabs<TKey extends string>({ actions, className, ...strip }: TabsProps<TKey>) {
    return (
        <nav className={`flex items-center gap-4 border-b border-[var(--vora-border-subtle)] pb-3 ${className ?? ''}`}>
            <TabStrip {...strip} className="flex-1" />
            {actions && <div className="flex shrink-0 items-center gap-2">{actions}</div>}
        </nav>
    );
}
