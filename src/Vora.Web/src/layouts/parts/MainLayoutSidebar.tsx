import VoraLogo from '../../components/Client/Primitives/VoraLogo';
import { useEffect, useRef, useState } from 'react';
import { NavLink } from 'react-router-dom';
import type { NavItem } from '../MainLayout';
import { isKeyboardFocus } from '../../utils/keyboardFocus';
import MenuHandle from './MenuHandle';
import { useIsPhone } from '../../hooks/useIsPhone';
import { useNavNameTag } from './useNavNameTag';
import { renderNavIcon, renderNavIconOrDefault } from './navIcons';
import { dropIndex } from '../../utils/navOrder';
import { reorderListProps, reorderRowProps, useTouchReorder } from '../../hooks/useTouchReorder';
import IconButton from '../../components/Client/Primitives/IconButton';
import Button from '../../components/Client/Primitives/Button';

interface MainLayoutSidebarProps {
    navItems: NavItem[];
    pinnedItems: NavItem[];
    isEditingNav: boolean;
    onToggleEditNav: (editing: boolean) => void;
    onMoveItem: (from: number, to: number) => void;
    onTogglePin: (id: string, itemServerId?: string) => void;
    collapsed: boolean;
    /** The template keeps the menu to its icons: nothing opens it but Edit Navigation. */
    iconsOnly?: boolean;
    /** The template hides the menu at the side of the page until someone goes to it. */
    autoHide?: boolean;
    /** The template shrinks the menu to its icons, and it opens over the page while someone uses it. */
    autoCollapse?: boolean;
    onToggleCollapsed: () => void;
    downloads?: { path: string; count: number };
    downloadsOnly?: boolean;
    pin?: { pinned: boolean; onToggle: () => void };
}

// Visible from the first moment on the way out, so the focus can go in, and to the last on the way back.
const COMING_OUT = 'md:[transition:transform_300ms,translate_300ms]';
const GOING_BACK = 'md:invisible md:-translate-x-[calc(100%+24px)] md:[transition:transform_300ms,translate_300ms,visibility_0s_300ms]';

// Over the search and the profile button from the first moment, and until it is folded again.
const OVER_THE_BAR = 'md:z-[101] md:[transition:width_300ms]';
const BACK_UNDER_THE_BAR = 'md:z-20 md:[transition:width_300ms,z-index_0s_300ms]';

const navItemStyle = (isActive: boolean): React.CSSProperties => ({
    background: isActive ? 'var(--vora-accent-soft)' : undefined,
    color: isActive ? 'var(--vora-accent-text)' : 'var(--vora-text-muted)',
});

export default function MainLayoutSidebar({
    navItems,
    pinnedItems,
    isEditingNav,
    onToggleEditNav,
    onMoveItem,
    onTogglePin,
    collapsed,
    iconsOnly = false,
    autoHide = false,
    autoCollapse = false,
    onToggleCollapsed,
    downloads,
    downloadsOnly = false,
    pin,
}: MainLayoutSidebarProps) {
    const [dragIndex, setDragIndex] = useState<number | null>(null);
    const [drop, setDrop] = useState<{ over: number; after: boolean } | null>(null);
    const refocusKey = useRef<string | null>(null);
    const handles = useRef(new Map<string, HTMLButtonElement>());

    const touch = useTouchReorder(onMoveItem);
    const activeDragIndex = touch.drag ? touch.drag.from : dragIndex;
    const activeDrop = touch.drag ? { over: touch.drag.over, after: touch.drag.after } : drop;

    const keyOf = (item: NavItem) => `${item.serverId || 'local'}-${item.id}`;
    const hides = autoHide && !isEditingNav;
    const shrinks = autoCollapse && !autoHide && !iconsOnly;
    const foldsAway = shrinks || (!autoHide && !iconsOnly && pin !== undefined && !pin.pinned);
    const [peek, setPeek] = useState({ hovered: false, focused: false });
    const [isOpened, setIsOpened] = useState(false);
    const isOut = hides && (peek.hovered || isOpened);
    const slotRef = useRef<HTMLDivElement>(null);
    const showButtonRef = useRef<HTMLButtonElement>(null);
    const rail = ((collapsed && !autoHide) || shrinks || iconsOnly) && !isEditingNav;
    const peeking = foldsAway && rail && (peek.hovered || peek.focused || isOpened);
    const folded = rail && !peeking;
    const nameTag = useNavNameTag(iconsOnly && rail);
    const tooltip = (name: string) => (folded && !iconsOnly ? name : undefined);
    const foldedLink = folded ? 'md:justify-center md:px-0' : '';
    const foldedLabel = folded ? 'md:sr-only' : undefined;

    useEffect(() => {
        if (!refocusKey.current) return;
        handles.current.get(refocusKey.current)?.focus();
        refocusKey.current = null;
    }, [navItems]);

    useEffect(() => {
        if (!isOpened) return;
        const links = slotRef.current?.querySelectorAll<HTMLElement>('nav a, a') ?? [];
        (Array.from(links).find(link => link.getAttribute('aria-current') === 'page') ?? links[0])?.focus();
    }, [isOpened]);

    useEffect(() => {
        if (!isOpened || !shrinks) return;
        const closeOutside = (e: PointerEvent) => {
            if (e.target instanceof Node && !slotRef.current?.contains(e.target)) setIsOpened(false);
        };
        document.addEventListener('pointerdown', closeOutside);
        return () => document.removeEventListener('pointerdown', closeOutside);
    }, [isOpened, shrinks]);

    const endDrag = () => {
        setDragIndex(null);
        setDrop(null);
    };

    const moveWithKeyboard = (e: React.KeyboardEvent, item: NavItem, index: number) => {
        const to = e.key === 'ArrowUp' ? index - 1 : e.key === 'ArrowDown' ? index + 1 : null;
        if (to === null || to < 0 || to >= navItems.length) return;
        e.preventDefault();
        refocusKey.current = keyOf(item);
        onMoveItem(index, to);
    };

    const hideHandlers = {
        onPointerEnter: (e: React.PointerEvent) => {
            if (e.pointerType !== 'touch') setPeek(was => ({ ...was, hovered: true }));
        },
        onPointerLeave: () => setPeek(was => ({ ...was, hovered: false })),
        onBlur: (e: React.FocusEvent) => {
            if (!e.currentTarget.contains(e.relatedTarget)) setIsOpened(false);
        },
        onKeyDown: (e: React.KeyboardEvent) => {
            if (e.key !== 'Escape' || !isOut) return;
            e.preventDefault();
            setIsOpened(false);
            setPeek(was => ({ ...was, hovered: false }));
            showButtonRef.current?.focus();
        },
        onClick: (e: React.MouseEvent) => {
            if (e.target instanceof Element && e.target.closest('a')) setIsOpened(false);
        },
    };

    // A finger has no hover: its first tap on the icons opens the menu, as the mouse does by going there.
    // A phone's drawer is open already.
    const byTouch = useRef(false);
    const isPhone = useIsPhone();
    const tapHandlers = !shrinks ? {} : {
        onPointerDownCapture: (e: React.PointerEvent) => { byTouch.current = e.pointerType === 'touch'; },
        onClickCapture: (e: React.MouseEvent) => {
            if (!folded || isPhone || !byTouch.current) return;
            e.preventDefault();
            e.stopPropagation();
            setIsOpened(true);
        },
    };

    const peekHandlers = !shrinks && (pin === undefined || iconsOnly) ? {} : {
        onPointerEnter: (e: React.PointerEvent) => {
            if (e.pointerType !== 'touch') setPeek(was => ({ ...was, hovered: true }));
        },
        onPointerLeave: () => setPeek(was => ({ ...was, hovered: false })),
        onFocus: (e: React.FocusEvent) => setPeek(was => ({ ...was, focused: isKeyboardFocus(e.target) })),
        onBlur: (e: React.FocusEvent) => {
            if (e.currentTarget.contains(e.relatedTarget)) return;
            setIsOpened(false);
            setPeek(was => ({ ...was, focused: false }));
        },
        onClick: (e: React.MouseEvent) => {
            if (e.target instanceof Element && e.target.closest('a')) setIsOpened(false);
        },
    };

    const panel = (
        <div
            {...nameTag.handlers}
            data-testid="sidebar-panel"
            className={`vora-nav-frame z-20 flex w-64 flex-col transition-all duration-300 ${folded ? 'md:w-[4.5rem]' : ''}${foldsAway ? ' md:absolute md:inset-y-0 md:left-0' : ''}${peeking || isOut ? ' md:shadow-[var(--vora-shadow-overlay)]' : ''}${hides ? ` md:absolute md:inset-y-0 md:left-0 ${isOut ? COMING_OUT : GOING_BACK}` : ''}`}
        >
            <div className={`flex items-center justify-between p-6 ${folded ? 'md:flex-col md:gap-4 md:px-0 md:py-5' : ''}`}>
                <div className="flex items-center">
                    <VoraLogo size={28} />
                    <h1
                        className={`m-0 text-2xl font-semibold tracking-wide ${folded ? 'md:sr-only' : ''}`}
                        style={{ color: 'var(--vora-text-primary)', letterSpacing: '-0.02em' }}
                        aria-label="Vora"
                    >
                        ora
                    </h1>
                </div>
                {!isEditingNav && !iconsOnly && !autoHide && !shrinks && (
                    <div className={`flex items-center gap-1 ${folded ? 'md:flex-col' : ''}`}>
                        {pin && (
                            <IconButton shape="square"
                                type="button"
                                onClick={() => {
                                    setPeek({ hovered: false, focused: false });
                                    pin.onToggle();
                                }}
                                aria-label="Pin sidebar"
                                aria-pressed={pin.pinned}
                                title={pin.pinned ? 'Unpin the sidebar so it folds away on its own' : 'Pin the sidebar so it stays as it is'}
                                className="h-8 w-8 shrink-0 max-md:hidden"
                                style={{
                                    color: pin.pinned ? 'var(--vora-accent-text)' : 'var(--vora-text-muted)',
                                    background: pin.pinned ? 'var(--vora-accent-soft)' : undefined,
                                }}
                            >
                                <svg className="h-5 w-5" fill="none" stroke="currentColor" strokeWidth={1.75} strokeLinecap="round" strokeLinejoin="round" viewBox="0 0 24 24" aria-hidden="true">
                                    <path d="M12 17v5" />
                                    <path d="M9 10.76a2 2 0 0 1-1.11 1.79l-1.78.9A2 2 0 0 0 5 15.24V16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1v-.76a2 2 0 0 0-1.11-1.79l-1.78-.9A2 2 0 0 1 15 10.76V7a1 1 0 0 1 1-1 2 2 0 0 0 0-4H8a2 2 0 0 0 0 4 1 1 0 0 1 1 1z" />
                                </svg>
                            </IconButton>
                        )}
                        {!foldsAway && (
                            <IconButton shape="square"
                                type="button"
                                onClick={onToggleCollapsed}
                                aria-label={folded ? 'Expand sidebar' : 'Collapse sidebar'}
                                aria-expanded={!folded}
                                title={folded ? 'Expand sidebar' : 'Collapse sidebar'}
                                className="h-8 w-8 shrink-0 max-md:hidden"
                                style={{ color: 'var(--vora-text-muted)' }}
                            >
                                <svg className={`h-5 w-5 transition-transform ${folded ? 'rotate-180' : ''}`} fill="none" stroke="currentColor" strokeWidth={1.75} strokeLinecap="round" strokeLinejoin="round" viewBox="0 0 24 24" aria-hidden="true">
                                    <polyline points="7 7 2 12 7 17" />
                                    <line x1="10" y1="6" x2="21" y2="6" />
                                    <line x1="13" y1="12" x2="21" y2="12" />
                                    <line x1="10" y1="18" x2="21" y2="18" />
                                </svg>
                            </IconButton>
                        )}
                    </div>
                )}
            </div>

            {!isEditingNav ? (
                <>
                    {!downloadsOnly && <div className={`mb-4 space-y-1 px-4 ${folded ? 'md:px-2' : ''}`}>
                        <NavLink
                            to="/"
                            end
                            title={tooltip('Home')}
                            data-nav-name="Home"
                            className={({ isActive }) => `flex items-center gap-3 rounded-md px-3 py-2 text-sm font-semibold transition-colors ${foldedLink} ${isActive ? '' : 'vora-row-interactive hover:text-[var(--vora-text-primary)]'}`}
                            style={({ isActive }) => navItemStyle(isActive)}
                        >
                            <svg className="h-5 w-5" fill="none" stroke="currentColor" strokeWidth={1.75} viewBox="0 0 24 24">
                                <path strokeLinecap="round" strokeLinejoin="round" d="M3 12 12 3l9 9" />
                                <path strokeLinecap="round" strokeLinejoin="round" d="M5 10v10h4v-6h6v6h4V10" />
                            </svg>
                            <span className={foldedLabel}>Home</span>
                        </NavLink>
                    </div>}

                    <div className={`flex-1 overflow-y-auto px-4 ${folded ? 'md:px-2' : ''}`}>
                        <div className="space-y-1">
                            {[...pinnedItems].sort((a, b) => a.order - b.order).map(item => {
                                const icon = renderNavIconOrDefault(item.type === 'library' ? item.mediaType : item.id, 'w-5 h-5');
                                return (
                                    <NavLink
                                        key={`${item.serverId || 'local'}-${item.id}`}
                                        to={item.path}
                                        title={tooltip(item.title)}
                                        data-nav-name={item.serverName ? `${item.title} · ${item.serverName}` : item.title}
                                        className={({ isActive }) => `flex items-center gap-3 rounded-md px-3 py-2.5 text-sm font-medium transition-colors ${foldedLink} ${isActive ? '' : 'vora-row-interactive hover:text-[var(--vora-text-primary)]'}`}
                                        style={({ isActive }) => navItemStyle(isActive)}
                                    >
                                        {icon}
                                        <span className={`min-w-0 flex-1 ${foldedLabel ?? ''}`}>
                                            <span className="block">{item.title}</span>
                                            {item.serverName && <span className="block text-[10px] font-normal" style={{ color: 'var(--vora-text-disabled)' }}>{item.serverName}</span>}
                                        </span>
                                    </NavLink>
                                );
                            })}
                            {downloads && (
                                <NavLink
                                    to={downloads.path}
                                    title={tooltip('Downloads')}
                                    data-nav-name="Downloads"
                                    className={({ isActive }) => `flex items-center gap-3 rounded-md px-3 py-2.5 text-sm font-medium transition-colors ${foldedLink} ${isActive ? '' : 'vora-row-interactive hover:text-[var(--vora-text-primary)]'}`}
                                    style={({ isActive }) => navItemStyle(isActive)}
                                >
                                    {renderNavIcon('downloads', 'w-5 h-5')}
                                    <span className={`min-w-0 flex-1 ${foldedLabel ?? ''}`}>Downloads</span>
                                    {downloads.count > 0 && (
                                        <span
                                            aria-label={`${downloads.count} downloading`}
                                            className={`shrink-0 rounded-full bg-[var(--vora-accent-500)] px-2 py-0.5 text-xs font-semibold tabular-nums text-[var(--vora-accent-contrast)] ${folded ? 'md:sr-only' : ''}`}
                                        >
                                            {downloads.count}
                                        </span>
                                    )}
                                </NavLink>
                            )}
                        </div>
                    </div>

                    {!downloadsOnly && <div className={`p-4 ${folded ? 'md:px-2' : ''}`} style={{ borderTop: '1px solid var(--vora-border-subtle)' }}>
                        <button
                            type="button"
                            onClick={() => onToggleEditNav(true)}
                            title={tooltip('Edit Navigation')}
                            data-nav-name="Edit Navigation"
                            className={`flex w-full cursor-pointer items-center gap-2 rounded-md px-3 py-2 text-sm font-medium transition-colors vora-row-interactive hover:text-[var(--vora-text-primary)] ${foldedLink}`}
                            style={{ color: 'var(--vora-text-muted)' }}
                        >
                            <svg className="h-5 w-5" fill="none" stroke="currentColor" strokeWidth={1.75} viewBox="0 0 24 24">
                                <line x1="4" y1="21" x2="4" y2="14" />
                                <line x1="4" y1="10" x2="4" y2="3" />
                                <line x1="12" y1="21" x2="12" y2="12" />
                                <line x1="12" y1="8" x2="12" y2="3" />
                                <line x1="20" y1="21" x2="20" y2="16" />
                                <line x1="20" y1="12" x2="20" y2="3" />
                                <line x1="1" y1="14" x2="7" y2="14" />
                                <line x1="9" y1="8" x2="15" y2="8" />
                                <line x1="17" y1="16" x2="23" y2="16" />
                            </svg>
                            <span className={foldedLabel}>Edit Navigation</span>
                        </button>
                    </div>}
                </>
            ) : (
                <div className="flex flex-1 flex-col overflow-hidden" style={{ background: 'color-mix(in srgb, var(--vora-bg-surface) 60%, transparent)' }}>
                    <div
                        className="px-6 py-2 text-xs font-semibold uppercase tracking-widest"
                        style={{
                            background: 'var(--vora-bg-raised)',
                            color: 'var(--vora-text-muted)',
                            borderBottom: '1px solid var(--vora-border-subtle)',
                        }}
                    >
                        Manage sidebar
                    </div>
                    <p className="px-4 pt-3 text-xs" style={{ color: 'var(--vora-text-disabled)' }}>Drag to reorder. Pin to show in the sidebar.</p>
                    <div {...reorderListProps} className="flex-1 space-y-1 overflow-y-auto p-2" onDragLeave={e => { if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setDrop(null); }}>
                        {navItems.map((item, index) => {
                            const icon = renderNavIcon(item.type === 'library' ? item.mediaType : item.id, 'w-4 h-4');
                            const key = keyOf(item);
                            const showLine = activeDrop !== null && activeDragIndex !== null && activeDrop.over === index && dropIndex(activeDragIndex, index, activeDrop.after) !== activeDragIndex;
                            return (
                                <div
                                    key={key}
                                    {...reorderRowProps(index)}
                                    data-testid={`nav-row-${item.id}`}
                                    draggable
                                    onDragStart={e => {
                                        e.dataTransfer.effectAllowed = 'move';
                                        e.dataTransfer.setData('text/plain', key);
                                        setDragIndex(index);
                                    }}
                                    onDragOver={e => {
                                        if (dragIndex === null) return;
                                        e.preventDefault();
                                        e.dataTransfer.dropEffect = 'move';
                                        const box = e.currentTarget.getBoundingClientRect();
                                        const after = e.clientY > box.top + box.height / 2;
                                        if (drop?.over !== index || drop.after !== after) setDrop({ over: index, after });
                                    }}
                                    onDrop={e => {
                                        e.preventDefault();
                                        if (dragIndex !== null && drop !== null) {
                                            const to = dropIndex(dragIndex, drop.over, drop.after);
                                            if (to !== dragIndex) onMoveItem(dragIndex, to);
                                        }
                                        endDrag();
                                    }}
                                    onDragEnd={endDrag}
                                    className="group relative flex cursor-grab items-center justify-between rounded-md p-2 transition-colors active:cursor-grabbing"
                                    style={{
                                        background: 'var(--vora-bg-sunken)',
                                        border: '1px solid var(--vora-border-subtle)',
                                        opacity: activeDragIndex === index ? 0.4 : 1,
                                    }}
                                >
                                    {showLine && (
                                        <span
                                            aria-hidden="true"
                                            className="pointer-events-none absolute left-1 right-1 h-0.5 rounded-full"
                                            style={{ background: 'var(--vora-accent-500)', [activeDrop.after ? 'bottom' : 'top']: -3 }}
                                        />
                                    )}
                                    <div className="flex items-center gap-2">
                                        <IconButton shape="square"
                                            type="button"
                                            ref={node => { if (node) handles.current.set(key, node); else handles.current.delete(key); }}
                                            onKeyDown={e => moveWithKeyboard(e, item, index)}
                                            {...touch.handleProps(index)}
                                            aria-label={`Move ${item.title}. Use the up and down arrow keys.`}
                                            title="Drag to reorder"
                                            className="touch-none p-0.5"
                                            style={{ color: 'var(--vora-text-disabled)' }}
                                        >
                                            <svg className="h-4 w-4" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
                                                <circle cx="9" cy="6" r="1.6" /><circle cx="15" cy="6" r="1.6" />
                                                <circle cx="9" cy="12" r="1.6" /><circle cx="15" cy="12" r="1.6" />
                                                <circle cx="9" cy="18" r="1.6" /><circle cx="15" cy="18" r="1.6" />
                                            </svg>
                                        </IconButton>
                                        <div className="flex w-4 shrink-0 justify-center" style={{ color: item.isPinned ? 'var(--vora-text-secondary)' : 'var(--vora-text-disabled)' }}>
                                            {icon}
                                        </div>
                                        <div className="flex w-28 flex-col">
                                            <span className="truncate text-sm font-medium" title={item.title} style={{ color: item.isPinned ? 'var(--vora-text-primary)' : 'var(--vora-text-muted)' }}>
                                                {item.title}
                                            </span>
                                            {item.serverName && <span className="truncate text-[10px]" title={item.serverName} style={{ color: 'var(--vora-text-disabled)' }}>{item.serverName}</span>}
                                        </div>
                                    </div>
                                    <IconButton shape="square"
                                        type="button"
                                        onClick={() => onTogglePin(item.id, item.serverId)}
                                        className="p-1.5"
                                        title={item.isPinned ? 'Unpin' : 'Pin'}
                                        style={{
                                            color: item.isPinned ? 'var(--vora-accent-text)' : 'var(--vora-text-disabled)',
                                            background: item.isPinned ? 'var(--vora-accent-soft)' : undefined,
                                        }}
                                    >
                                        <svg className="h-4 w-4" fill="currentColor" viewBox="0 0 20 20"><path d="M5 4a2 2 0 012-2h6a2 2 0 012 2v14l-5-2.5L5 18V4z" /></svg>
                                    </IconButton>
                                </div>
                            );
                        })}
                    </div>
                    <div className="p-4" style={{ borderTop: '1px solid var(--vora-border-subtle)', background: 'var(--vora-bg-sunken)' }}>
                        <Button variant="primary"
                            type="button"
                            onClick={() => onToggleEditNav(false)}
                            className="w-full"
                        >
                            Done
                        </Button>
                    </div>
                </div>
            )}
        </div>
    );

    if (hides) {
        return (
            <div ref={slotRef} className="shrink-0 max-md:contents md:relative md:z-[101] md:w-0" {...hideHandlers}>
                <div aria-hidden="true" className="absolute inset-y-0 left-0 w-3 max-md:hidden" />
                <div className="max-md:hidden"><MenuHandle ref={showButtonRef} isOut={isOut} onClick={() => setIsOpened(true)} /></div>
                {panel}
                {nameTag.tag}
            </div>
        );
    }

    return (
        <div
            ref={slotRef}
            className={foldsAway
                ? `vora-nav-slot shrink-0 max-md:contents md:relative ${peeking ? OVER_THE_BAR : BACK_UNDER_THE_BAR} ${rail ? 'md:w-[4.5rem]' : 'md:w-64'}`
                : 'contents'}
            {...peekHandlers} {...tapHandlers}
        >
            {panel}
            {nameTag.tag}
        </div>
    );
}
