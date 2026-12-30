import { readdirSync, readFileSync } from 'node:fs';
import { join, relative, sep } from 'node:path';
import { describe, expect, it } from 'vitest';

const ROOT = join(process.cwd(), 'src');

const RAW_BUTTONS_ALLOWED: Record<string, number> = {
    'components/Client/Primitives/ActionMenu.tsx': 4,
    'components/Client/Primitives/Button.tsx': 1,
    'components/Client/Primitives/Chip.tsx': 1,
    'components/Client/Primitives/DetailHero.tsx': 2,
    'components/Client/Primitives/IconButton.tsx': 1,
    'components/Client/Primitives/LetterRail.tsx': 1,
    'components/Client/Primitives/MenuItem.tsx': 1,
    'components/Client/Primitives/StarRating.tsx': 2,
    'components/Client/Primitives/Switch.tsx': 1,
    'components/Client/Primitives/Tabs.tsx': 1,
    'components/Client/Primitives/TrailerOverlay.tsx': 1,
    'components/Client/Primitives/VideoCard.tsx': 1,
    'components/Collections/CreateCollectionModal.tsx': 1,
    'components/Collections/EditCollectionModal.tsx': 1,
    'components/Collections/LockButton.tsx': 1,
    'components/Collections/VoraPosterPicker.tsx': 1,
    'components/Common/IconSelect.tsx': 1,
    'components/Layout/SearchBar.tsx': 1,
    'components/Media/EpisodeList.tsx': 1,
    'components/Media/FixMatchModal.tsx': 1,
    'components/Media/MusicMetadataEditModal.tsx': 1,
    'components/Player/Controls/PlayerButtons.tsx': 2,
    'components/Player/LiveRadioPlayer.tsx': 1,
    'components/Player/LiveTvPlayer.tsx': 2,
    'components/Player/NowPlaying/NowPlayingControls.tsx': 2,
    'components/Player/NowPlayingFullscreen.tsx': 1,
    'components/Player/Panels/SubtitleTracksPanel.tsx': 1,
    'components/Player/RadioNowPlaying.tsx': 1,
    'dialogs/Dialog.tsx': 2,
    'layouts/parts/MainLayoutSidebar.tsx': 1,
    'pages/Client/Audio/Music/AiPlaylistsSection.tsx': 1,
    'pages/Client/Audio/Music/ArtistBiography.tsx': 1,
    'pages/Client/Audio/Music/BrowseTile.tsx': 1,
    'pages/Client/Audio/Music/MusicAlbumsView.tsx': 1,
    'pages/Client/Audio/Music/MusicArtistView.tsx': 2,
    'pages/Client/Audio/Music/MusicForYouView.tsx': 1,
    'pages/Client/Audio/Music/MusicRecapView.tsx': 2,
    'pages/Client/Audio/MusicTab.tsx': 4,
    'pages/Client/Audio/PodcastsTab.tsx': 3,
    'pages/Client/CalendarPage.tsx': 2,
    'pages/Client/LiveTv/DvrDashboard.tsx': 1,
    'pages/Client/Playlists/PlaylistsPage.tsx': 3,
};

function clientSources(dir: string): string[] {
    return readdirSync(dir, { withFileTypes: true }).flatMap(entry => {
        const path = join(dir, entry.name);
        if (entry.isDirectory()) return entry.name === 'Admin' || entry.name === 'test' ? [] : clientSources(path);
        return entry.name.endsWith('.tsx') && !entry.name.includes('.test.') ? [path] : [];
    });
}

const files = clientSources(ROOT)
    .map(path => ({ name: relative(ROOT, path).split(sep).join('/'), source: readFileSync(path, 'utf8') }))
    .filter(file => !/(^|\/)(Admin|RuleTree)/.test(file.name));

describe('client screens use the shared controls', () => {
    it('adds no raw button outside the content tiles already listed', () => {
        const over = files.flatMap(file => {
            const count = file.source.match(/<button\b/g)?.length ?? 0;
            const allowed = RAW_BUTTONS_ALLOWED[file.name] ?? 0;
            return count > allowed ? [`${file.name}: ${count} raw buttons, ${allowed} allowed`] : [];
        });
        expect(over).toEqual([]);
    });

    it('types in no radius', () => {
        const typed = files.flatMap(file => (file.source.match(/rounded(?:-[a-z]+)?-\[\d[^\]]*\]|borderRadius: ['"]?\d+(?:px)?['"]?[,\s}]/g) ?? [])
            .filter(match => !/borderRadius: ['"]?0/.test(match))
            .map(match => `${file.name}: ${match}`));
        expect(typed).toEqual([]);
    });

    it('types in no colour class', () => {
        const typed = files.flatMap(file => (file.source.match(/\b(?:bg|text|border|ring|from|to|via)-\[#[0-9a-fA-F]{3,8}\]/g) ?? []).map(match => `${file.name}: ${match}`));
        expect(typed).toEqual([]);
    });
});
