import { useState } from 'react';
import type { TemplateDevice, ThemeManifest } from '../../../theme/types';
import Button from '../../Client/Primitives/Button';
import Chip from '../../Client/Primitives/Chip';
import MediaCard from '../../Client/Primitives/MediaCard';
import MediaGrid from '../../Client/Primitives/MediaGrid';
import MediaRow, { MediaRowItem } from '../../Client/Primitives/MediaRow';
import Tabs from '../../Client/Primitives/Tabs';
import { renderNavIconOrDefault } from '../../../layouts/parts/navIcons';
import AuthLayout from '../../../layouts/AuthLayout';
import { PREVIEW_TITLES } from './previewArt';

export type PreviewPage = 'home' | 'title' | 'signIn';

const MENU = [
    { icon: 'discovery', label: 'Home' },
    { icon: 'Movie', label: 'Movies' },
    { icon: 'TvShow', label: 'TV Shows' },
    { icon: 'Music', label: 'Music' },
];

function Menu({ iconsOnly }: { iconsOnly: boolean }) {
    return (
        <div className="vora-nav-slot flex shrink-0">
            <nav aria-label="Sample menu" className={`vora-nav-frame flex flex-col gap-1 px-3 py-6 ${iconsOnly ? 'w-[4.5rem]' : 'w-60'}`}>
                {MENU.map(({ icon, label }, index) => (
                    <button
                        key={label}
                        type="button"
                        title={label}
                        className={`vora-focus-fill flex items-center gap-3 rounded-lg px-3 py-2 text-sm font-medium ${iconsOnly ? 'justify-center' : ''}`}
                        style={index === 0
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

const card = ({ title, year, imageUrl }: typeof PREVIEW_TITLES[number], fill = false) => (
    <MediaCard key={title} title={title} captionLines={[year]} imageUrl={imageUrl} uncachedImage fill={fill} onClick={() => undefined} />
);

const inRow = (title: typeof PREVIEW_TITLES[number]) => <MediaRowItem key={title.title}>{card(title)}</MediaRowItem>;

function HomePage() {
    const [tab, setTab] = useState('all');
    return (
        <div className="space-y-8 py-8 max-md:py-5">
            <div className="px-8 max-md:px-4">
                <h1 className="m-0 mb-5 text-3xl font-semibold max-md:text-2xl">Home</h1>
                <Tabs
                    active={tab}
                    onChange={setTab}
                    tabs={[{ key: 'all', label: 'Everything' }, { key: 'movies', label: 'Movies' }, { key: 'shows', label: 'TV Shows' }]}
                />
                <div className="mt-5 flex flex-wrap items-center gap-3">
                    <Button variant="primary">Play</Button>
                    <Button>More details</Button>
                    <Chip selected>Unwatched</Chip>
                    <Chip>2024</Chip>
                </div>
            </div>
            <MediaRow title="Recently added">{PREVIEW_TITLES.map(inRow)}</MediaRow>
            <MediaGrid title="Library" className="px-8 max-md:px-4">{PREVIEW_TITLES.map(title => card(title, true))}</MediaGrid>
        </div>
    );
}

function TitlePage() {
    const [title, ...others] = PREVIEW_TITLES;
    return (
        <div data-vora-title-page="" className="space-y-8 py-10 max-md:py-5">
            <div className="flex gap-8 px-8 max-md:gap-4 max-md:px-4">
                <div className="shrink-0"><MediaCard title={title.title} imageUrl={title.imageUrl} uncachedImage hideCaption size="lg" /></div>
                <div className="min-w-0 self-end">
                    <h1 className="m-0 text-4xl font-semibold max-md:text-2xl">{title.title}</h1>
                    <p className="mt-2 text-sm" style={{ color: 'var(--vora-text-muted)' }}>{title.year} · 1h 52m · Drama</p>
                    <p className="mt-4 max-w-xl text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                        The keeper of a small lighthouse finds a letter that was posted forty years ago, and sets out to deliver it.
                    </p>
                    <div className="mt-5 flex flex-wrap gap-3">
                        <Button variant="primary">Play</Button>
                        <Button>Watchlist</Button>
                    </div>
                </div>
            </div>
            <MediaRow title="More like this">{others.map(inRow)}</MediaRow>
        </div>
    );
}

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

    const size = manifest.style?.navigation?.size;
    return (
        <div data-vora-client="" className="flex h-screen overflow-hidden" style={{ color: 'var(--vora-text-primary)' }}>
            {device !== 'phone' && <Menu iconsOnly={size === 'icons' || (device === 'tv' && size === undefined)} />}
            <main className="min-w-0 flex-1 overflow-y-auto">{page === 'title' ? <TitlePage /> : <HomePage />}</main>
        </div>
    );
}
