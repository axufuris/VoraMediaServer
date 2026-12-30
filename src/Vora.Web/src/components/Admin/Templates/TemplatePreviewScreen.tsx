import type { ComponentType } from 'react';
import type { TemplateDevice, ThemeManifest } from '../../../theme/types';
import Button from '../../Client/Primitives/Button';
import { renderNavIconOrDefault } from '../../../layouts/parts/navIcons';
import AuthLayout from '../../../layouts/AuthLayout';
import { HomePage, LibraryPage, MenusPage, SeasonPage, TitlePage } from './previewPages';

export type PreviewPage = 'home' | 'library' | 'title' | 'season' | 'menus' | 'signIn';

const MENU = [
    { icon: 'discovery', label: 'Home' },
    { icon: 'Movie', label: 'Movies' },
    { icon: 'TvShow', label: 'TV Shows' },
    { icon: 'Music', label: 'Music' },
];

const MENU_ENTRY: Partial<Record<PreviewPage, string>> = { home: 'Home', library: 'Movies', title: 'Movies', season: 'TV Shows' };

function Menu({ iconsOnly, open }: { iconsOnly: boolean; open?: string }) {
    return (
        <div className="vora-nav-slot flex shrink-0">
            <nav aria-label="Sample menu" className={`vora-nav-frame flex flex-col gap-1 px-3 py-6 ${iconsOnly ? 'w-[4.5rem]' : 'w-60'}`}>
                {MENU.map(({ icon, label }) => (
                    <button
                        key={label}
                        type="button"
                        title={label}
                        className={`vora-focus-fill flex items-center gap-3 rounded-lg px-3 py-2 text-sm font-medium ${iconsOnly ? 'justify-center' : ''}`}
                        style={label === open
                            ? { background: 'var(--vora-accent-soft)', color: 'var(--vora-accent-text)' }
                            : { color: 'var(--vora-text-muted)' }}
                    >
                        {renderNavIconOrDefault(icon, 'h-5 w-5')}
                        <span className={iconsOnly ? 'sr-only' : undefined}>{label}</span>
                    </button>
                ))}
            </nav>
        </div>
    );
}

const PAGES: Record<Exclude<PreviewPage, 'signIn'>, ComponentType> = {
    home: HomePage,
    library: LibraryPage,
    title: TitlePage,
    season: SeasonPage,
    menus: MenusPage,
};

export default function TemplatePreviewScreen({ manifest, page, device }: { manifest: ThemeManifest; page: PreviewPage; device: TemplateDevice }) {
    if (page === 'signIn') {
        return (
            <AuthLayout title="Welcome back" subtitle="Sign in to continue">
                <div className="space-y-4">
                    <input aria-label="Email" placeholder="Email" className="vora-input w-full" />
                    <Button variant="primary" className="w-full">Sign in</Button>
                </div>
            </AuthLayout>
        );
    }

    const Page = PAGES[page];
    const size = manifest.style?.navigation?.size;
    return (
        <div data-vora-client="" className="flex h-screen overflow-hidden" style={{ color: 'var(--vora-text-primary)' }}>
            {device !== 'phone' && <Menu open={MENU_ENTRY[page]} iconsOnly={size === 'icons' || (device === 'tv' && size === undefined)} />}
            <main className="min-w-0 flex-1 overflow-y-auto"><Page /></main>
        </div>
    );
}
