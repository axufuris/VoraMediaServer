import type { ThemeManifest } from '../../../theme/types';
import HolidayBanner from '../../Client/Primitives/HolidayBanner';
import VoraLogo from '../../Client/Primitives/VoraLogo';
import { renderNavIconOrDefault } from '../../../layouts/parts/navIcons';
import MenuHandle from '../../../layouts/parts/MenuHandle';
import { menuCanOpen, menuHides, menuShrinks, menuStrip, tvMenuWidth } from './previewDevice';

const ENTRIES = [
    { icon: 'home', label: 'Home' },
    { icon: 'Movie', label: 'Movies' },
    { icon: 'TvShow', label: 'TV Shows' },
    { icon: 'Music', label: 'Music' },
];

// The TV app's own width (240 dp) on a preview 1280 wide.
const TV_OPEN_WIDTH = 320;
const OUT_OF_SIGHT = 'invisible -translate-x-[calc(100%+24px)]';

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

/** Folds to icons when its button is pressed, and the page takes the space. One that hides or shrinks opens over the page. */
export function WebMenu({ manifest, current, isOpen, onToggle }: PreviewMenuProps) {
    const hides = menuHides(manifest);
    const shrinks = menuShrinks(manifest);
    const showNames = isOpen && !(hides && manifest.style?.navigation?.size === 'icons');
    return (
        <div className={`z-10 flex shrink-0 ${hides ? 'relative w-0' : shrinks ? 'relative' : ''}`} style={shrinks ? { width: menuStrip(manifest, 'web', isOpen) } : undefined}>
            {hides && <MenuHandle isOut={isOpen} onClick={onToggle} />}
            <nav aria-label="Sample menu" className={`vora-nav-frame flex flex-col gap-1 py-4 transition-all duration-300 ${showNames ? 'w-64 px-4' : 'w-[4.5rem] px-2'} ${hides || shrinks ? 'absolute inset-y-0 left-0' : ''} ${hides && !isOpen ? OUT_OF_SIGHT : ''}`}>
                <div className={`mb-3 flex items-center ${showNames ? 'justify-between pl-2' : 'flex-col gap-3'}`}>
                    {showNames ? <PreviewWordmark /> : <VoraLogo size={28} />}
                    {!hides && menuCanOpen(manifest) && <MenuButton label={isOpen ? 'Fold the menu' : 'Open the menu'} isOpen={isOpen} onToggle={onToggle} />}
                </div>
                <Entries current={current} showNames={showNames} />
            </nav>
        </div>
    );
}

/** The search and the profile button, which float over the page. */
export function WebBar({ hasGreeting }: { hasGreeting: boolean }) {
    return (
        <header className="vora-floating-bar pointer-events-none relative z-[1] flex h-16 shrink-0 items-center gap-4 px-8">
            <div className="min-w-0 flex-1">
                <p className="vora-float m-0 max-w-xl rounded-full px-4 py-2 text-base" style={{ color: 'var(--vora-text-muted)' }}>Search</p>
            </div>
            {hasGreeting && <HolidayBanner className="max-w-md shadow-[var(--vora-shadow-md)]" />}
            <span className="vora-float flex h-11 items-center rounded-[var(--vora-shape-icon-button)] px-1.5">
                <span className="flex h-8 w-8 items-center justify-center rounded-full text-sm font-semibold" style={{ background: 'var(--vora-accent-500)', color: 'var(--vora-accent-contrast)' }}>V</span>
            </span>
        </header>
    );
}

/** A strip that is always there and opens over the page while the remote is on it. */
export function TvMenu({ manifest, current, isOpen }: PreviewMenuProps) {
    const navigation = manifest.style?.navigation;
    const hasNames = navigation?.size === 'full' && !menuShrinks(manifest);
    const hides = menuHides(manifest);
    const opensWide = isOpen && navigation?.size !== 'icons';
    return (
        <div className="relative z-10 shrink-0" style={{ width: menuStrip(manifest, 'tv', isOpen) }}>
            <nav
                aria-label="Sample menu"
                className={`vora-nav-frame absolute inset-y-0 left-0 flex flex-col gap-1 overflow-hidden px-2 py-6 transition-all duration-200 ${hides && !isOpen ? OUT_OF_SIGHT : ''}`}
                style={{ width: opensWide ? TV_OPEN_WIDTH : tvMenuWidth(manifest) }}
            >
                <Entries current={current} showNames={opensWide || hasNames} hasFocus={isOpen} />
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
