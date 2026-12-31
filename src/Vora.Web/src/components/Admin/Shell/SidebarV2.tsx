import { useEffect, useState } from 'react';
import { NavLink, useLocation, useParams } from 'react-router-dom';
import { pluginAdminService } from '../../../api/System/pluginAdminService';
import { usePendingRequestCount } from '../../../hooks/usePendingRequestCount';
import StatusDot from '../Primitives/StatusDot';
import { ADMIN_NAV, Icons, NAV_SECTIONS, navEntryAt, resolveAdminPath, type IconName } from './adminNavData';
import NavGroup from './NavGroup';
import ServerVersionBadge from './ServerVersionBadge';
import { useOpenNavGroups } from './useOpenNavGroups';

interface NavItemProps {
    to: string;
    label: string;
    icon: IconName;
    end?: boolean;
    statusTone?: 'ok' | 'warn' | 'error' | 'info' | 'neutral';
    count?: number;
}

function PendingCount({ count }: { count?: number }) {
    if (!count) return null;
    return (
        <span
            className="ml-auto inline-flex h-5 min-w-5 items-center justify-center rounded-full bg-[var(--vora-danger-500)] px-1.5 text-[11px] font-bold leading-none tabular-nums text-[var(--vora-text-primary)]"
            aria-label={`${count} pending`}
        >
            {count > 99 ? '99+' : count}
        </span>
    );
}

function NavItem({ to, label, icon, end, statusTone, count }: NavItemProps) {
    return (
        <NavLink
            to={to}
            end={end}
            className="vora-nav-item vora-focus-fill group"
        >
            {({ isActive }) => (
                <>
                    {isActive && (
                        <span className="absolute left-0 top-1.5 bottom-1.5 w-0.5 bg-[var(--vora-accent-500)] rounded-full" />
                    )}
                    <svg className="w-4 h-4 shrink-0" fill="none" stroke="currentColor" viewBox="0 0 24 24">{Icons[icon]}</svg>
                    <span className="flex-1 truncate">{label}</span>
                    {statusTone && <StatusDot tone={statusTone} />}
                    <PendingCount count={count} />
                </>
            )}
        </NavLink>
    );
}

export default function SidebarV2() {
    const { serverId } = useParams<{ serverId?: string }>();
    const { pathname } = useLocation();
    const { isOpen, toggle } = useOpenNavGroups(navEntryAt(pathname, serverId)?.section, pathname);
    const pendingRequests = usePendingRequestCount(serverId);
    const [pluginsTone, setPluginsTone] = useState<'ok' | 'warn' | 'error' | 'info' | 'neutral' | undefined>(undefined);

    useEffect(() => {
        pluginAdminService.getPlugins(serverId)
            .then(plugins => {
                // Wave 1: a soft warning indicator when 0 plugins are enabled — gives the dot a chance to exist.
                // Real health states come in a later wave.
                const enabledCount = plugins.filter(p => p.isEnabled).length;
                if (plugins.length > 0 && enabledCount === 0) setPluginsTone('warn');
            })
            .catch(console.error);
    }, [serverId]);

    return (
        <aside
            className="vora-nav-frame w-[var(--vora-shell-sidebar-w)] shrink-0 flex flex-col"
        >
            <div className="flex-1 overflow-y-auto px-3 py-4 space-y-2">
                {NAV_SECTIONS.map(section => (
                    <NavGroup
                        key={section}
                        title={section}
                        open={isOpen(section)}
                        onToggle={() => toggle(section)}
                        badge={section === 'Overview' ? <PendingCount count={pendingRequests} /> : undefined}
                    >
                        {ADMIN_NAV.filter(entry => entry.section === section).map(entry => (
                            <NavItem
                                key={entry.pathTemplate}
                                to={resolveAdminPath(entry.pathTemplate, serverId)}
                                label={entry.label}
                                icon={entry.icon}
                                end={entry.end}
                                statusTone={entry.pathTemplate === '/admin/plugins' ? pluginsTone : undefined}
                                count={entry.pathTemplate === '/admin/requests' ? pendingRequests : undefined}
                            />
                        ))}
                    </NavGroup>
                ))}
            </div>

            <div className="border-t border-[var(--vora-border-subtle)] px-3 py-3">
                <NavLink
                    to={serverId ? `/server/${serverId}` : '/'}
                    className="vora-row-interactive vora-focus-fill flex items-center gap-2 px-3 py-2 rounded-[var(--vora-shape-button)] text-xs font-medium text-[var(--vora-text-muted)]"
                >
                    <svg className="w-3.5 h-3.5" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M15 19l-7-7 7-7" /></svg>
                    Back to Vora client
                </NavLink>
                <ServerVersionBadge />
            </div>
        </aside>
    );
}
