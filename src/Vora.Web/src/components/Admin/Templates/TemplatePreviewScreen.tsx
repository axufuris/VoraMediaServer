import type { ComponentType, CSSProperties } from 'react';
import { TemplateStyleContext } from '../../../theme/templateStyleContext';
import type { TemplateDevice, TemplateStyle, ThemeManifest } from '../../../theme/types';
import Button from '../../Client/Primitives/Button';
import { TextField } from '../../Client/Primitives/Field';
import AuthLayout from '../../../layouts/AuthLayout';
import { menuStrip } from './previewDevice';
import { DrawerMenu, TvMenu, WebBar, WebMenu } from './previewMenu';
import { HomePage, LibraryPage, MenusPage, SeasonPage, TitlePage } from './previewPages';

export type PreviewPage = 'home' | 'library' | 'title' | 'season' | 'menus' | 'signIn';

const MENU_ENTRY: Partial<Record<PreviewPage, string>> = { home: 'Home', library: 'Movies', title: 'Movies', season: 'TV Shows' };

const PAGES: Record<Exclude<PreviewPage, 'signIn'>, ComponentType<{ device: TemplateDevice }>> = {
    home: HomePage,
    library: LibraryPage,
    title: TitlePage,
    season: SeasonPage,
    menus: MenusPage,
};

const NO_STYLE: TemplateStyle = {};

interface TemplatePreviewScreenProps {
    manifest: ThemeManifest;
    page: PreviewPage;
    device: TemplateDevice;
    isMenuOpen: boolean;
    onToggleMenu: () => void;
}

export default function TemplatePreviewScreen(props: TemplatePreviewScreenProps) {
    return <TemplateStyleContext value={props.manifest.style ?? NO_STYLE}><PreviewScreen {...props} /></TemplateStyleContext>;
}

function PreviewScreen({ manifest, page, device, isMenuOpen, onToggleMenu }: TemplatePreviewScreenProps) {
    if (page === 'signIn') {
        return (
            <AuthLayout title="Welcome back" subtitle="Sign in to continue">
                <div className="space-y-4">
                    <TextField aria-label="Email" placeholder="Email" />
                    <Button variant="primary" className="w-full">Sign in</Button>
                </div>
            </AuthLayout>
        );
    }

    const Page = PAGES[page];
    const isHandheld = device === 'phone' || device === 'tablet';
    const Menu = isHandheld ? DrawerMenu : device === 'tv' ? TvMenu : WebMenu;
    const strip = isHandheld ? 0 : menuStrip(manifest, device, isMenuOpen);
    const underMenu = isHandheld ? undefined : { '--vora-row-reach': '100vw', marginLeft: -strip, paddingLeft: strip };
    return (
        <div data-vora-client="" className={`relative flex h-screen overflow-hidden ${isHandheld ? 'flex-col' : ''}`} style={{ color: 'var(--vora-text-primary)' }}>
            <Menu manifest={manifest} current={MENU_ENTRY[page]} isOpen={isMenuOpen} onToggle={onToggleMenu} />
            <div className="flex min-h-0 min-w-0 flex-1 flex-col">
                {device === 'web' && <WebBar hasGreeting={page === 'home'} />}
                <main className="isolate min-h-0 flex-1 overflow-y-auto" style={{ scrollbarWidth: 'none', ...underMenu } as CSSProperties}><Page device={device} /></main>
            </div>
        </div>
    );
}
