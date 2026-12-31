import { useState } from 'react';
import PhoneNavDrawer from '../../Layout/PhoneNavDrawer';
import Button from '../../Client/Primitives/Button';
import { SelectField, TextField } from '../../Client/Primitives/Field';
import IconButton from '../../Client/Primitives/IconButton';
import { TabStrip } from '../../Client/Primitives/Tabs';
import CheckboxRow from '../Primitives/CheckboxRow';
import FieldLabel from '../Primitives/FieldLabel';
import HealthBadge from '../Primitives/HealthBadge';
import ListCard from '../Primitives/ListCard';
import PageHeader from '../Primitives/PageHeader';
import Segmented from '../Primitives/Segmented';
import StatCard from '../Primitives/StatCard';
import SwitchRow from '../Primitives/SwitchRow';
import { ADMIN_NAV, Icons } from '../Shell/adminNavData';

export type ThemePreviewPage = 'dashboard' | 'settings' | 'dialogs';

const OPEN_PAGE: Record<ThemePreviewPage, string> = { dashboard: '/admin', settings: '/admin/settings', dialogs: '/admin/users' };
const SHOWN_ENTRIES = ADMIN_NAV.slice(0, 13);
const SECTIONS = [...new Set(SHOWN_ENTRIES.map(entry => entry.section))];

function PreviewMenu({ page }: { page: ThemePreviewPage }) {
    return (
        <aside className="vora-nav-frame flex w-[var(--vora-shell-sidebar-w)] shrink-0 flex-col">
            <div className="flex-1 space-y-6 overflow-y-auto px-3 py-4" style={{ scrollbarWidth: 'none' }}>
                {SECTIONS.map(section => (
                    <div key={section}>
                        <h3 className="mb-1.5 px-3 text-[10px] font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">{section}</h3>
                        <div className="space-y-0.5">
                            {SHOWN_ENTRIES.filter(entry => entry.section === section).map(entry => {
                                const isOpen = entry.pathTemplate === OPEN_PAGE[page];
                                return (
                                    <a key={entry.pathTemplate} aria-current={isOpen ? 'page' : undefined} className="vora-nav-item">
                                        {isOpen && <span className="absolute bottom-1.5 left-0 top-1.5 w-0.5 rounded-full bg-[var(--vora-accent-500)]" />}
                                        <svg className="h-4 w-4 shrink-0" fill="none" stroke="currentColor" viewBox="0 0 24 24">{Icons[entry.icon]}</svg>
                                        <span className="flex-1 truncate">{entry.label}</span>
                                    </a>
                                );
                            })}
                        </div>
                    </div>
                ))}
            </div>
        </aside>
    );
}

const TASKS = [
    { name: 'Scanning Movies', state: 'Running', tone: 'info', share: 64 },
    { name: 'Refreshing artwork', state: 'Finished', tone: 'ok', share: 100 },
    { name: 'Finding skip markers', state: 'Waiting', tone: 'warn', share: 0 },
    { name: 'Nightly backup', state: 'Failed', tone: 'error', share: 30 },
] as const;

function DashboardPage() {
    return (
        <>
            <PageHeader title="Dashboard" description="What your server is doing right now." actions={<><Button>View logs</Button><Button variant="primary">Scan libraries</Button></>} />
            <div className="space-y-6 px-8 pt-6 max-md:px-4">
                <div className="grid grid-cols-4 gap-4 max-md:grid-cols-2">
                    <StatCard label="Streams" value={3} tone="accent" />
                    <StatCard label="Titles" value="4,218" />
                    <StatCard label="Free space" value="2.1" unit="TB" tone="success" />
                    <StatCard label="Requests" value={5} tone="warn" />
                </div>
                <ListCard title="Background tasks" description="The last four." actions={<Button size="xs">Clear finished</Button>}>
                    {TASKS.map(task => (
                        <div key={task.name} className="flex items-center gap-4 border-b border-[var(--vora-border-subtle)] px-5 py-3 last:border-b-0">
                            <div className="min-w-0 flex-1">
                                <p className="m-0 truncate text-sm font-medium text-[var(--vora-text-primary)]">{task.name}</p>
                                <div className="mt-2 h-1.5 overflow-hidden rounded-full bg-[var(--vora-bg-sunken)]">
                                    <div className="h-full rounded-full bg-[var(--vora-accent-500)]" style={{ width: `${task.share}%` }} />
                                </div>
                            </div>
                            <HealthBadge tone={task.tone}>{task.state}</HealthBadge>
                        </div>
                    ))}
                </ListCard>
            </div>
        </>
    );
}

const SETTINGS_TABS = [{ key: 'core', label: 'Core' }, { key: 'streaming', label: 'Streaming' }, { key: 'storage', label: 'Storage' }];
const QUALITY = [{ value: 'auto', label: 'Automatic' }, { value: 'high', label: 'High' }, { value: 'low', label: 'Low' }];

function SettingsPage() {
    const [tab, setTab] = useState('core');
    const [quality, setQuality] = useState('auto');
    const [isOn, setIsOn] = useState(true);
    const [isChecked, setIsChecked] = useState(true);
    return (
        <>
            <PageHeader title="System Settings" description="How this server works." actions={<Button variant="primary">Save changes</Button>}>
                <TabStrip tabs={SETTINGS_TABS} active={tab} onChange={setTab} />
            </PageHeader>
            <div className="grid grid-cols-2 gap-6 px-8 pt-6 max-md:grid-cols-1 max-md:px-4">
                <div className="vora-card space-y-5 p-5">
                    <div>
                        <FieldLabel htmlFor="preview-name">Server name</FieldLabel>
                        <TextField id="preview-name" defaultValue="Living room server" />
                        <p className="m-0 mt-1 text-xs text-[var(--vora-text-muted)]">Shown in every app that connects.</p>
                    </div>
                    <div>
                        <FieldLabel htmlFor="preview-language">Language</FieldLabel>
                        <SelectField id="preview-language" defaultValue="en"><option value="en">English</option><option value="es">Spanish</option></SelectField>
                    </div>
                    <TextField aria-label="Address" placeholder="An empty field" />
                </div>
                <div className="vora-card space-y-5 p-5">
                    <SwitchRow id="preview-watch" label="Watch folders for new files" description="Adds a title soon after its file appears." checked={isOn} onChange={setIsOn} />
                    <CheckboxRow label="Keep a copy of artwork" checked={isChecked} onChange={setIsChecked} />
                    <Segmented label="Quality" options={QUALITY} value={quality} onSelect={setQuality} />
                    <div className="flex flex-wrap gap-2 border-t border-[var(--vora-border-subtle)] pt-4">
                        <Button>Test</Button>
                        <Button variant="danger-soft">Reset</Button>
                        <Button disabled>Turned off</Button>
                    </div>
                </div>
            </div>
        </>
    );
}

function DialogsPage() {
    return (
        <>
            <PageHeader title="Users & Access" description="Menus and dialogs open over a page like this one." />
            <div className="space-y-2 px-8 pt-6 max-md:px-4">
                {(['success', 'warning', 'danger', 'info'] as const).map(status => (
                    <p key={status} className="m-0 rounded-lg px-4 py-3 text-sm" style={{ background: `var(--vora-${status}-soft)`, color: `var(--vora-${status}-text)` }}>
                        {{ success: 'The backup finished.', warning: 'This library has not been scanned for a month.', danger: 'The folder could not be opened.', info: 'An update is ready.' }[status]}
                    </p>
                ))}
            </div>
            <div className="relative mx-8 mt-6 overflow-hidden rounded-lg max-md:mx-4">
                <div aria-hidden="true" className="absolute inset-0 grid grid-cols-3 gap-3 p-3">
                    {['A', 'B', 'C', 'D', 'E', 'F'].map(name => <div key={name} className="vora-card p-4 text-sm">Account {name}</div>)}
                </div>
                <div className="vora-scrim relative flex flex-wrap items-center justify-center gap-10 p-10 max-md:p-5">
                    <div className="vora-panel w-56 overflow-hidden rounded-lg py-1">
                        <span className="vora-menu-item">Edit access</span>
                        <span className="vora-menu-item" data-tone="muted">Email a reset link</span>
                        <span className="vora-menu-item" data-tone="danger">Delete account</span>
                    </div>
                    <div className="vora-panel w-full max-w-md rounded-[var(--vora-shape-dialog)] p-6">
                        <h2 className="m-0 text-lg font-semibold text-[var(--vora-text-primary)]">Delete this account?</h2>
                        <p className="m-0 mt-2 text-sm text-[var(--vora-text-secondary)]">Its profiles and watch history are deleted too.</p>
                        <div className="mt-5 flex justify-end gap-2"><Button>Cancel</Button><Button variant="danger">Delete</Button></div>
                    </div>
                </div>
            </div>
        </>
    );
}

const PAGES = { dashboard: DashboardPage, settings: SettingsPage, dialogs: DialogsPage };

/** A sample of the server admin, drawn with its own parts. */
export default function ThemePreviewScreen({ page }: { page: ThemePreviewPage }) {
    const [isMenuOpen, setIsMenuOpen] = useState(false);
    const Page = PAGES[page];
    return (
        <div data-vora-admin="" className="flex h-screen w-full flex-col overflow-hidden">
            <header className="vora-top-bar flex h-[var(--vora-shell-topbar-h)] shrink-0 items-center gap-3 px-4">
                <IconButton type="button" shape="square" className="h-8 w-8 md:hidden" aria-label="Open the menu in the preview" onClick={() => setIsMenuOpen(true)}>
                    <svg className="h-5 w-5" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeWidth={2} d="M4 6h16M4 12h16M4 18h16" /></svg>
                </IconButton>
                <span className="text-sm font-semibold text-[var(--vora-text-primary)]">Living room server</span>
                <span className="text-sm text-[var(--vora-text-muted)] max-md:hidden">Admin</span>
                <HealthBadge tone="ok" className="ml-auto">Up to date</HealthBadge>
            </header>
            <div className="flex min-h-0 flex-1 overflow-hidden">
                <PhoneNavDrawer open={isMenuOpen} onClose={() => setIsMenuOpen(false)}><PreviewMenu page={page} /></PhoneNavDrawer>
                <main className="min-w-0 flex-1 overflow-y-auto pb-8" style={{ scrollbarWidth: 'none' }}><Page /></main>
            </div>
        </div>
    );
}
