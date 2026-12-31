import type { ComponentType, CSSProperties } from 'react';
import { TemplateStyleContext } from '../../../theme/templateStyleContext';
import type { TemplateDevice, TemplateStyle, ThemeManifest } from '../../../theme/types';
import Button from '../../Client/Primitives/Button';
import { TextField } from '../../Client/Primitives/Field';
import AuthLayout from '../../../layouts/AuthLayout';
import { isHandheld, menuStrip, pageHasMenu, type PreviewPage } from './previewDevice';
import { DrawerMenu, TvMenu, WebBar, WebMenu } from './previewMenu';
import { HomePage, LibraryPage, MenusPage, SeasonPage, TitlePage } from './previewPages';
import { TouchHomePage, TouchLibraryPage, TouchSeasonPage, TouchTitlePage } from './previewTouchPages';
import { TvHomePage, TvLibraryPage, TvSeasonPage, TvTitlePage } from './previewTvPages';

const MENU_ENTRY: Partial<Record<PreviewPage, string>> = { home: 'Home', library: 'Movies', title: 'Movies', season: 'TV Shows' };

type Pages = Record<Exclude<PreviewPage, 'signIn'>, ComponentType<{ device: TemplateDevice; hasPicture: boolean }>>;

const TOUCH_PAGES: Pages = { home: TouchHomePage, library: TouchLibraryPage, title: TouchTitlePage, season: TouchSeasonPage, menus: MenusPage };

const PAGES: Record<TemplateDevice, Pages> = {
    web: { home: HomePage, library: LibraryPage, title: TitlePage, season: SeasonPage, menus: MenusPage },
    tv: { home: TvHomePage, library: TvLibraryPage, title: TvTitlePage, season: TvSeasonPage, menus: MenusPage },
    tablet: TOUCH_PAGES,
    phone: TOUCH_PAGES,
};

const HANDHELD_PICTURES = { '--vora-person-w-sm': '104px', '--vora-video-w': '240px' };

// The apps' own card and text sizes. The web's come from the width of the window, as a phone's do.
const SIZES: Partial<Record<TemplateDevice, Record<string, string>>> = {
    tv: {
        '--vora-card-w-md': '104px',
        '--vora-card-min-w': '104px',
        '--vora-card-gap': '12px',
        '--vora-card-title-size': '12px',
        '--vora-card-caption-size': '10px',
        '--vora-row-gutter': '36px',
        '--vora-person-w-sm': '78px',
        '--vora-video-w': '240px',
    },
    tablet: { '--vora-card-w-md': '132px', '--vora-card-min-w': '110px', '--vora-card-gap': '12px', '--vora-row-gutter': '24px', ...HANDHELD_PICTURES },
    phone: HANDHELD_PICTURES,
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

    const Page = PAGES[device][page];
    const isTouch = isHandheld(device);
    const Menu = isTouch ? DrawerMenu : device === 'tv' ? TvMenu : WebMenu;
    const strip = isTouch ? 0 : menuStrip(manifest, device, isMenuOpen);
    const underMenu = isTouch ? undefined : { '--vora-row-reach': '100vw', marginLeft: -strip, paddingLeft: strip };
    return (
        <div data-vora-client="" className={`relative flex h-screen overflow-hidden ${isTouch ? 'flex-col' : ''}`} style={{ color: 'var(--vora-text-primary)', ...SIZES[device] } as CSSProperties}>
            {pageHasMenu(page, device) && <Menu manifest={manifest} current={MENU_ENTRY[page]} isOpen={isMenuOpen} onToggle={onToggleMenu} />}
            <div className="flex min-h-0 min-w-0 flex-1 flex-col">
                {device === 'web' && <WebBar hasGreeting={page === 'home'} />}
                <main className="isolate min-h-0 flex-1 overflow-y-auto" style={{ scrollbarWidth: 'none', ...underMenu } as CSSProperties}><Page device={device} hasPicture={!!manifest.backgrounds?.canvas} /></main>
            </div>
        </div>
    );
}
