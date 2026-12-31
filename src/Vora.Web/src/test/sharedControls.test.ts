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

const RAW_FIELDS_ALLOWED: Record<string, number> = {
    'components/Audio/MusicSearchToggle.tsx': 1,
    'components/Client/Primitives/Field.tsx': 3,
    'components/Layout/SearchBar.tsx': 1,
    'components/Player/LiveTvPlayer.tsx': 1,
    'components/Player/NowPlaying/NowPlayingControls.tsx': 1,
    'pages/Client/LiveTv/LiveTvGuide.tsx': 1,
};

const ADMIN_RAW_BUTTONS_ALLOWED: Record<string, number> = {
    'components/Admin/ExternalConnections/ConnectionTiles.tsx': 2,
    'components/Admin/ExternalConnections/SetupInstructions.tsx': 1,
    'components/Admin/FolderBrowser/FolderBrowserModal.tsx': 3,
    'components/Admin/Primitives/ChoiceCard.tsx': 1,
    'components/Admin/Primitives/InfoTip.tsx': 1,
    'components/Admin/Primitives/Segmented.tsx': 1,
    'components/Admin/Requests/ApprovalRulesEditor.tsx': 1,
    'components/Admin/Shell/AccountMenu.tsx': 1,
    'components/Admin/Shell/ActivityPill.tsx': 1,
    'components/Admin/Shell/GlobalSearchTrigger.tsx': 1,
    'components/Admin/Shell/SearchPalette.tsx': 1,
    'components/Admin/Shell/ServerSwitcher.tsx': 2,
    'components/Admin/Templates/TemplateFieldControl.tsx': 2,
    'components/Admin/Templates/previewMenu.tsx': 3,
    'components/Admin/Users/AccountPanel.tsx': 1,
    'pages/Admin/AuthorizedDevicesPage.tsx': 1,
    'pages/Admin/DashboardPage.tsx': 2,
    'pages/Admin/LogsPage.tsx': 1,
    'pages/Admin/PluginsPage.tsx': 1,
    'pages/Admin/SetupGuide/SetupGuidePage.tsx': 1,
    'pages/Admin/SignInProvidersPage.tsx': 1,
    'pages/Admin/Templates/TemplateEditorPage.tsx': 2,
};

const ADMIN_RAW_FIELDS_ALLOWED: Record<string, number> = {
    'components/Admin/Integrations/OptionRow.tsx': 1,
    'components/Admin/Shell/SearchPalette.tsx': 1,
    'components/Admin/Templates/TemplateFieldControl.tsx': 5,
    'components/Admin/Templates/TemplatePreviewScreen.tsx': 1,
    'pages/Admin/Templates/TemplateEditorPage.tsx': 2,
};

/** A picture of a page a few pixels high, whose corners belong to the drawing. */
const DRAWINGS = ['components/Admin/Templates/ManifestCard.tsx'];

const FIELD_TAG = /<(?:select|textarea|input)\b/g;
const NOT_A_FIELD = /type="(?:checkbox|radio|file|range|color|hidden)"/;

/** The opening tag at `start`, which ends at the first `>` outside braces. */
function openingTag(source: string, start: number): string {
    let depth = 0;
    for (let index = start; index < source.length; index++) {
        if (source[index] === '{') depth++;
        else if (source[index] === '}') depth--;
        else if (source[index] === '>' && depth === 0) return source.slice(start, index);
    }
    return source.slice(start);
}

function sources(dir: string, skip: string[] = []): string[] {
    return readdirSync(dir, { withFileTypes: true }).flatMap(entry => {
        const path = join(dir, entry.name);
        if (entry.isDirectory()) return skip.includes(entry.name) ? [] : sources(path, skip);
        return entry.name.endsWith('.tsx') && !entry.name.includes('.test.') ? [path] : [];
    });
}

const read = (path: string) => ({ name: relative(ROOT, path).split(sep).join('/'), source: readFileSync(path, 'utf8') });

const clientFiles = sources(ROOT, ['Admin', 'test']).map(read).filter(file => !/(^|\/)(Admin|RuleTree)/.test(file.name));
const adminFiles = ['components/Admin', 'pages/Admin'].flatMap(folder => sources(join(ROOT, folder))).map(read);

describe.each([
    { screens: 'client', files: clientFiles, buttonsAllowed: RAW_BUTTONS_ALLOWED, fieldsAllowed: RAW_FIELDS_ALLOWED },
    { screens: 'admin', files: adminFiles, buttonsAllowed: ADMIN_RAW_BUTTONS_ALLOWED, fieldsAllowed: ADMIN_RAW_FIELDS_ALLOWED },
])('$screens screens use the shared controls', ({ files, buttonsAllowed, fieldsAllowed }) => {
    it('adds no raw button outside the tiles and rows already listed', () => {
        const over = files.flatMap(file => {
            const count = file.source.match(/<button\b/g)?.length ?? 0;
            const allowed = buttonsAllowed[file.name] ?? 0;
            return count > allowed ? [`${file.name}: ${count} raw buttons, ${allowed} allowed`] : [];
        });
        expect(over).toEqual([]);
    });

    it('adds no raw text box or dropdown outside the ones already listed', () => {
        const over = files.flatMap(file => {
            const count = [...file.source.matchAll(FIELD_TAG)].filter(match => !NOT_A_FIELD.test(openingTag(file.source, match.index))).length;
            const allowed = fieldsAllowed[file.name] ?? 0;
            return count > allowed ? [`${file.name}: ${count} raw fields, ${allowed} allowed`] : [];
        });
        expect(over).toEqual([]);
    });

    it('types in no radius', () => {
        const typed = files.filter(file => !DRAWINGS.includes(file.name)).flatMap(file => (file.source.match(/rounded(?:-[a-z]+)?-\[\d[^\]]*\]|borderRadius: ['"]?\d+(?:px)?['"]?[,\s}]/g) ?? [])
            .filter(match => !/borderRadius: ['"]?0/.test(match))
            .map(match => `${file.name}: ${match}`));
        expect(typed).toEqual([]);
    });

    it('types in no colour class', () => {
        const typed = files.flatMap(file => (file.source.match(/\b(?:bg|text|border|ring|from|to|via)-\[#[0-9a-fA-F]{3,8}\]/g) ?? []).map(match => `${file.name}: ${match}`));
        expect(typed).toEqual([]);
    });
});
