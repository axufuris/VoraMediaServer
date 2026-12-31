import type { ThemeManifest } from '../../../theme/types';
import VoraLogo from '../../Client/Primitives/VoraLogo';
import { renderNavIconOrDefault } from '../../../layouts/parts/navIcons';
import { menuCanOpen } from './previewDevice';

const ENTRIES = [
    { icon: 'home', label: 'Home' },
    { icon: 'Movie', label: 'Movies' },
    { icon: 'TvShow', label: 'TV Shows' },
    { icon: 'Music', label: 'Music' },
];

// The TV app's own widths (52, 200 and 240 dp) on a preview 1280 wide.
const TV_ICONS_WIDTH = 69;
const TV_NAMES_WIDTH = 267;
const TV_OPEN_WIDTH = 320;
const FLOATING_GAP = 12;

interface PreviewMenuProps {
    manifest: ThemeManifest;
    current?: string;
    isOpen: boolean;
    onToggle: () => void;
}

function Entries({ current, showNames, hasFocus = false }: { current?: string; showNames: boolean; hasFocus?: boolean }) {
    return ENTRIES.map(({ icon, label }) => {
        const colors = hasFocus
            ? { background: 'var(--vora-accent-500)', color: 'var(--vora-accent-contrast)' }
            : { background: 'var(--vora-accent-soft)', color: 'var(--vora-accent-text)' };
        return (
            <button
                key={label}
                type="button"
                title={label}
                className={`vora-focus-fill flex items-center gap-3 whitespace-nowrap rounded-lg px-3 py-2 text-sm font-medium ${showNames ? '' : 'justify-center'}`}
                style={label === current ? colors : { color: 'var(--vora-text-muted)' }}
            >
                {renderNavIconOrDefault(icon, 'h-5 w-5')}
                <span className={showNames ? undefined : 'sr-only'}>{label}</span>
            </button>
        );
    });
}

function PreviewWordmark() {
    return (
        <span role="img" aria-label="Vora" className="flex items-center text-xl font-semibold">
            <VoraLogo size={26} />
            <span aria-hidden="true">ora</span>
        </span>
    );
}

function MenuButton({ label, isOpen, onToggle }: { label: string; isOpen: boolean; onToggle: () => void }) {
    return (
        <button
            type="button"
            aria-label={label}
            aria-expanded={isOpen}
            title={label}
            onClick={onToggle}
            className="vora-focus-fill flex h-9 w-9 shrink-0 cursor-pointer items-center justify-center rounded-md"
            style={{ color: 'var(--vora-text-primary)' }}
        >
            <svg className="h-5 w-5" fill="none" stroke="currentColor" strokeWidth={2} strokeLinecap="round" viewBox="0 0 24 24" aria-hidden="true">
                <path d="M4 6h16M4 12h16M4 18h16" />
            </svg>
        </button>
    );
}

/** Folds to icons when its button is pressed, and the page takes the space. */
export function WebMenu({ manifest, current, isOpen, onToggle }: PreviewMenuProps) {
    return (
        <div className="vora-nav-slot flex shrink-0">
            <nav aria-label="Sample menu" className={`vora-nav-frame flex flex-col gap-1 py-4 transition-all duration-300 ${isOpen ? 'w-64 px-4' : 'w-[4.5rem] px-2'}`}>
                <div className={`mb-3 flex items-center ${isOpen ? 'justify-between pl-2' : 'flex-col gap-3'}`}>
                    {isOpen ? <PreviewWordmark /> : <VoraLogo size={28} />}
                    {menuCanOpen(manifest) && <MenuButton label={isOpen ? 'Fold the menu' : 'Open the menu'} isOpen={isOpen} onToggle={onToggle} />}
                </div>
                <Entries current={current} showNames={isOpen} />
            </nav>
        </div>
    );
}

/** A strip that is always there and opens over the page while the remote is on it. */
export function TvMenu({ manifest, current, isOpen }: PreviewMenuProps) {
    const navigation = manifest.style?.navigation;
    const hasNames = navigation?.size === 'full';
    const strip = hasNames ? TV_NAMES_WIDTH : TV_ICONS_WIDTH;
    const gap = navigation?.placement === 'floating' ? FLOATING_GAP : 0;
    return (
        <div className="vora-nav-slot relative z-10 shrink-0" style={{ width: strip + gap }}>
            <nav
                aria-label="Sample menu"
                className="vora-nav-frame absolute inset-y-0 left-0 flex flex-col gap-1 overflow-hidden px-2 py-6 transition-all duration-200"
                style={{ width: isOpen ? TV_OPEN_WIDTH : strip }}
            >
                <Entries current={current} showNames={isOpen || hasNames} hasFocus={isOpen} />
            </nav>
        </div>
    );
}

/** Hidden until its button is tapped, then over the page. */
export function DrawerMenu({ current, isOpen, onToggle }: PreviewMenuProps) {
    return (
        <>
            <header className="flex shrink-0 items-center gap-2 px-3 py-2">
                <MenuButton label="Open the menu" isOpen={isOpen} onToggle={onToggle} />
                <PreviewWordmark />
            </header>
            {isOpen && (
                <div className="absolute inset-0 z-10 flex">
                    <nav aria-label="Sample menu" className="vora-nav-frame flex w-80 max-w-[85vw] flex-col gap-1 px-3 py-6">
                        <Entries current={current} showNames />
                    </nav>
                    <button type="button" aria-label="Close the menu" onClick={onToggle} className="min-w-0 flex-1" style={{ background: 'var(--vora-bg-overlay)' }} />
                </div>
            )}
        </>
    );
}
