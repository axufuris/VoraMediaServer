import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import OverlayEditor from './OverlayEditor';

const mocks = vi.hoisted(() => ({ getTemplateByMediaType: vi.fn(), saveTemplate: vi.fn(), deleteTemplate: vi.fn(), triggerGlobalSync: vi.fn(), alert: vi.fn(), confirm: vi.fn(), getLibraries: vi.fn(), getLibraryById: vi.fn() }));

vi.mock('../../../api/Streaming/overlayService', () => ({
    overlayService: { getTemplateByMediaType: mocks.getTemplateByMediaType, saveTemplate: mocks.saveTemplate, deleteTemplate: mocks.deleteTemplate, triggerGlobalSync: mocks.triggerGlobalSync },
}));
vi.mock('../../../api/Media/libraryService', () => ({
    libraryService: { getLibraries: mocks.getLibraries, getLibraryById: mocks.getLibraryById },
}));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ confirm: mocks.confirm, alert: mocks.alert }) }));

const SHIPPED_EXAMPLES = Object.keys(import.meta.glob('/public/Overlays/Examples/*'));

class NoopResizeObserver {
    observe() {}
    unobserve() {}
    disconnect() {}
}

const renderEditor = () => render(<MemoryRouter><OverlayEditor /></MemoryRouter>);

interface TestLibrary {
    id: string;
    name: string;
    type: string;
    thirdPartyRating1ProviderId?: string;
    thirdPartyRating2ProviderId?: string;
}

const serveLibraries = (libraries: TestLibrary[]) => {
    mocks.getLibraries.mockResolvedValue(libraries.map(({ id, name, type }) => ({ id, name, type, isBeingWatched: false })));
    mocks.getLibraryById.mockImplementation((id: string) => Promise.resolve(libraries.find(library => library.id === id)));
};

const measureTheCanvas = () => {
    // jsdom lays nothing out, and the editor draws badges only once it has measured its canvas.
    const measured: { mockRestore: () => void }[] = [];

    beforeEach(() => {
        measured.push(
            vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(300),
            vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(450),
        );
    });

    afterEach(() => {
        measured.splice(0).forEach(spy => spy.mockRestore());
    });
};

describe('the overlay editor', () => {
    beforeEach(() => {
        mocks.getTemplateByMediaType.mockReset();
        mocks.getTemplateByMediaType.mockResolvedValue(null);
        mocks.saveTemplate.mockReset().mockResolvedValue(undefined);
        mocks.deleteTemplate.mockReset().mockResolvedValue(undefined);
        mocks.triggerGlobalSync.mockReset().mockResolvedValue(undefined);
        mocks.alert.mockReset().mockResolvedValue(undefined);
        mocks.confirm.mockReset().mockResolvedValue(false);
        mocks.getLibraries.mockReset();
        mocks.getLibraryById.mockReset();
        serveLibraries([]);
        vi.stubGlobal('ResizeObserver', NoopResizeObserver);
    });

    it.each([
        ['Movie', 'harbor-lights'],
        ['TvShow', 'night-ferry'],
        ['Season', 'night-ferry-season-1'],
        ['Episode', 'night-ferry-last-boat-out'],
    ])('draws the %s canvas over made-up artwork that ships with the app', async (canvas, artwork) => {
        renderEditor();
        fireEvent.change(screen.getByDisplayValue('Movie Poster (2:3)'), { target: { value: canvas } });

        await waitFor(() => expect(screen.getByAltText('Canvas Mockup')).toHaveAttribute('src', `/Overlays/Examples/${artwork}.jpg`));
        expect(SHIPPED_EXAMPLES).toContain(`/public/Overlays/Examples/${artwork}.jpg`);
        expect(SHIPPED_EXAMPLES).toHaveLength(4);
    });

    it('previews the poster at the sizes the clients draw it', async () => {
        renderEditor();
        await waitFor(() => expect(mocks.getTemplateByMediaType).toHaveBeenCalled());
        const canvas = screen.getByTestId('overlay-canvas');

        expect(screen.getByRole('button', { name: 'Large' })).toHaveAttribute('aria-pressed', 'true');
        expect(canvas.style.width).toBe('');

        fireEvent.click(screen.getByRole('button', { name: 'Small' }));
        expect(canvas.style.width).toBe('104px');
        expect(screen.getByText(/TV poster or a phone card/)).toBeInTheDocument();

        fireEvent.click(screen.getByRole('button', { name: 'Card' }));
        expect(canvas.style.width).toBe('192px');
        expect(screen.getByRole('button', { name: 'Card' })).toHaveAttribute('aria-pressed', 'true');
    });

    it('opens with the corner box a viewer would see, so badges are placed clear of it', async () => {
        renderEditor();
        await waitFor(() => expect(mocks.getTemplateByMediaType).toHaveBeenCalled());
        const canvas = screen.getByTestId('overlay-canvas');

        expect(screen.getByLabelText('Watched Checkmark')).toBeChecked();
        expect(canvas.querySelector('svg path')).not.toBeNull();

        fireEvent.change(screen.getByDisplayValue('Movie Poster (2:3)'), { target: { value: 'Season' } });

        expect(screen.getByLabelText('Unplayed Count')).toBeChecked();
        expect(canvas).toHaveTextContent('3');

        fireEvent.change(screen.getByDisplayValue('Season Poster (2:3)'), { target: { value: 'Episode' } });

        expect(screen.getByLabelText('Watched Checkmark')).toBeChecked();
        expect(canvas).toHaveTextContent('E1');
    });

    it('draws the episode canvas box at three quarters, as a still card does', async () => {
        renderEditor();
        await waitFor(() => expect(mocks.getTemplateByMediaType).toHaveBeenCalled());
        const corner = () => screen.getByTestId('overlay-canvas').querySelector('svg path')?.closest('div[style*="container-type"]') as HTMLElement | null;

        expect(corner()?.style.left).toBe('');

        fireEvent.change(screen.getByDisplayValue('Movie Poster (2:3)'), { target: { value: 'Episode' } });

        expect(corner()?.style.left).toBe('25%');
    });

    it("draws the watched box with the client's own corner, measured from the canvas", async () => {
        renderEditor();
        await waitFor(() => expect(mocks.getTemplateByMediaType).toHaveBeenCalled());

        fireEvent.click(screen.getByLabelText('Watched Checkmark'));

        const corner = screen.getByTestId('overlay-canvas').querySelector('svg path')?.closest('div[style*="container-type"]') as HTMLElement | null;
        expect(corner).not.toBeNull();
        expect(corner?.className).toContain('inset-0');
    });

    describe('the Multi-Audio tag', () => {
        measureTheCanvas();

        const savedLayouts = () => mocks.saveTemplate.mock.calls.map(([payload]: [{ targetMediaType: string; configurationJson: string }]) => ({
            target: payload.targetMediaType,
            types: (JSON.parse(payload.configurationJson) as { type: string }[]).map(element => element.type),
        }));

        it.each([['Movie Poster (2:3)', 'Movie'], ['TV Show Poster (2:3)', 'TvShow'], ['Season Poster (2:3)', 'Season'], ['Episode Thumbnail (16:9)', 'Episode']])('is offered on the %s canvas', async (_name, value) => {
            renderEditor();
            await waitFor(() => expect(mocks.getTemplateByMediaType).toHaveBeenCalled());

            await act(async () => {
                fireEvent.change(screen.getByDisplayValue('Movie Poster (2:3)'), { target: { value } });
            });

            expect(screen.getByRole('button', { name: 'Multi-Audio' })).toBeEnabled();
        });

        it('adds the tag to the canvas once, with its badge picture, and saves it as a multi_audio element', async () => {
            renderEditor();
            await waitFor(() => expect(mocks.getTemplateByMediaType).toHaveBeenCalled());

            fireEvent.click(screen.getByRole('button', { name: 'Multi-Audio' }));

            expect(screen.getByRole('button', { name: 'Multi-Audio' })).toBeDisabled();
            expect(screen.getByTestId('overlay-canvas').querySelector('img[src="/Overlays/MultiAudio/MultiAudio.png"]')).not.toBeNull();

            fireEvent.click(screen.getByRole('button', { name: 'Save Template' }));

            await waitFor(() => expect(mocks.saveTemplate).toHaveBeenCalled());
            expect(savedLayouts()).toEqual([{ target: 'Movie', types: ['multi_audio'] }]);
        });

        it.each([
            ['Movie', 'Shown when the movie has audio in two or more languages. Commentary tracks don\'t count.'],
            ['Episode', 'Shown when the episode has audio in two or more languages. Commentary tracks don\'t count.'],
            ['Season', 'Shown when every episode of the season whose audio languages are known has two or more. Episodes not analyzed yet, with untagged audio, or missing are left out. Commentary tracks don\'t count.'],
            ['TvShow', 'Shown when at least one season (Specials don\'t count) has audio in two or more languages in every episode whose languages are known. Commentary tracks don\'t count.'],
        ])('says when the %s canvas draws it', async (value, hint) => {
            renderEditor();
            await waitFor(() => expect(mocks.getTemplateByMediaType).toHaveBeenCalled());
            await act(async () => {
                fireEvent.change(screen.getByDisplayValue('Movie Poster (2:3)'), { target: { value } });
            });

            expect(screen.queryByText(hint)).toBeNull();
            fireEvent.click(screen.getByRole('button', { name: 'Multi-Audio' }));

            expect(screen.getByText(hint)).toBeInTheDocument();
            expect(screen.getByRole('combobox', { description: hint })).toBeInTheDocument();
        });

        it('loads a saved tag back onto the canvas', async () => {
            mocks.getTemplateByMediaType.mockResolvedValue({
                id: 'movie-template',
                targetMediaType: 'Movie',
                configurationJson: JSON.stringify([{ type: 'multi_audio', xPct: 0.1, yPct: 0.1, widthPct: 0.25, heightPct: 0.08 }]),
            });
            renderEditor();

            await waitFor(() => expect(screen.getByTestId('overlay-canvas').querySelector('img[src="/Overlays/MultiAudio/MultiAudio.png"]')).not.toBeNull());
            expect(screen.getByRole('button', { name: 'Multi-Audio' })).toBeDisabled();
        });

        it('is copied to show and season posters with the rest of the layout', async () => {
            mocks.getTemplateByMediaType.mockImplementation((type: string) => Promise.resolve(type === 'Movie'
                ? {
                    id: 'movie-template',
                    targetMediaType: 'Movie',
                    configurationJson: JSON.stringify([
                        { type: 'resolution', xPct: 0.05, yPct: 0.05, widthPct: 0.25, heightPct: 0.08 },
                        { type: 'multi_audio', xPct: 0.05, yPct: 0.2, widthPct: 0.25, heightPct: 0.08 },
                    ]),
                }
                : null));
            renderEditor();
            fireEvent.click(await screen.findByRole('button', { name: 'Copy layout…' }));

            fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Copy layout' }));

            await waitFor(() => expect(mocks.alert).toHaveBeenCalledWith('Layout copied to TV show posters and season posters.'));
            expect(savedLayouts()).toEqual([
                { target: 'Movie', types: ['resolution', 'multi_audio'] },
                { target: 'TvShow', types: ['resolution', 'multi_audio'] },
                { target: 'Season', types: ['resolution', 'multi_audio'] },
            ]);
        });
    });

    describe('the ratings cluster preview', () => {
        measureTheCanvas();

        const cluster = JSON.stringify([{ type: 'composite_ratings', xPct: 0.8, yPct: 0.2, widthPct: 0.15, heightPct: 0.35 }]);
        const ratingBadges = () => Array.from(screen.getByTestId('overlay-canvas').querySelectorAll('img[src^="/Overlays/Rating/"]')).map(img => img.getAttribute('src'));
        const movies = { id: 'movies', name: 'Movies', type: 'Movie', thirdPartyRating1ProviderId: 'tmdb_rating', thirdPartyRating2ProviderId: 'mdblist_rotten_tomatoes' };
        const shows = { id: 'shows', name: 'Test Shows', type: 'TvShow', thirdPartyRating1ProviderId: 'omdb_imdb', thirdPartyRating2ProviderId: '' };

        beforeEach(() => {
            mocks.getTemplateByMediaType.mockImplementation((type: string) =>
                Promise.resolve({ id: `${type}-template`, targetMediaType: type, configurationJson: cluster }));
        });

        it('starts on the sources the movie libraries use, and says which they are', async () => {
            serveLibraries([movies, shows]);
            renderEditor();

            expect(await screen.findByText('Movies: TMDB, then Rotten Tomatoes')).toBeInTheDocument();
            expect(screen.queryByText(/Test Shows/)).toBeNull();
            expect(ratingBadges()).toEqual(['/Overlays/Rating/Vora.png', '/Overlays/Rating/TMDb.png', '/Overlays/Rating/RT-Crit-Fresh.png']);
            expect(screen.getByLabelText('Top · server rating (preview)')).toHaveDisplayValue('Vora');
            expect(screen.getByLabelText('Middle · library rating 1 (preview)')).toHaveDisplayValue('TMDb');
            expect(screen.getByLabelText('Bottom · library rating 2 (preview)')).toHaveDisplayValue('Rotten Tomatoes (Critic)');
        });

        it('draws no badge for a library rating with no source', async () => {
            serveLibraries([movies, shows]);
            renderEditor();
            await screen.findByText('Movies: TMDB, then Rotten Tomatoes');

            fireEvent.change(screen.getByDisplayValue('Movie Poster (2:3)'), { target: { value: 'Season' } });

            await waitFor(() => expect(screen.getByText('Test Shows: IMDb, then nothing')).toBeInTheDocument());
            await waitFor(() => expect(ratingBadges()).toEqual(['/Overlays/Rating/Vora.png', '/Overlays/Rating/IMDb.png']));
            expect(screen.getByLabelText('Bottom · library rating 2 (preview)')).toHaveDisplayValue('None');
        });

        it('says when no library of the canvas kind exists', async () => {
            serveLibraries([movies]);
            renderEditor();
            await screen.findByText('Movies: TMDB, then Rotten Tomatoes');

            fireEvent.change(screen.getByDisplayValue('Movie Poster (2:3)'), { target: { value: 'Episode' } });

            await waitFor(() => expect(screen.getByText(/No TV libraries yet/)).toBeInTheDocument());
            await waitFor(() => expect(ratingBadges()).toEqual(['/Overlays/Rating/Vora.png']));
        });

        it('lets the admin try other badges in the preview without saving them', async () => {
            serveLibraries([movies]);
            renderEditor();
            await screen.findByText('Movies: TMDB, then Rotten Tomatoes');

            fireEvent.change(screen.getByLabelText('Middle · library rating 1 (preview)'), { target: { value: '/Overlays/Rating/IMDb.png' } });

            expect(ratingBadges()).toEqual(['/Overlays/Rating/Vora.png', '/Overlays/Rating/IMDb.png', '/Overlays/Rating/RT-Crit-Fresh.png']);
            fireEvent.click(screen.getByRole('button', { name: 'Save Template' }));
            await waitFor(() => expect(mocks.saveTemplate).toHaveBeenCalled());
            expect(JSON.parse(mocks.saveTemplate.mock.calls[0][0].configurationJson)).toEqual(JSON.parse(cluster));
        });
    });

    describe('copying a layout to the other portrait posters', () => {
        const layout = JSON.stringify([{ type: 'composite_ratings', xPct: 0.8, yPct: 0.5, widthPct: 0.15, heightPct: 0.35 }]);

        beforeEach(() => {
            mocks.getTemplateByMediaType.mockImplementation((type: string) =>
                Promise.resolve(type === 'Movie' ? { id: 'movie-template', targetMediaType: 'Movie', configurationJson: layout } : null));
        });

        const copiedTo = () => mocks.saveTemplate.mock.calls.map(([payload]: [{ targetMediaType: string; configurationJson: string }]) => payload);

        it('offers the other portrait canvases, all picked, and saves the same badges to each', async () => {
            renderEditor();
            fireEvent.click(await screen.findByRole('button', { name: 'Copy layout…' }));

            const dialog = screen.getByRole('dialog');
            expect(within(dialog).getByText('Copy layout to portrait posters')).toBeInTheDocument();
            expect(within(dialog).getByLabelText('TV show posters')).toBeChecked();
            expect(within(dialog).getByLabelText('Season posters')).toBeChecked();
            expect(within(dialog).queryByLabelText('Movie posters')).toBeNull();
            expect(within(dialog).queryByText(/Episode thumbnails are landscape/)).toBeInTheDocument();

            fireEvent.click(within(dialog).getByRole('button', { name: 'Copy layout' }));

            await waitFor(() => expect(mocks.alert).toHaveBeenCalledWith('Layout copied to TV show posters and season posters.'));
            const saved = copiedTo();
            expect(saved.map(payload => payload.targetMediaType)).toEqual(['Movie', 'TvShow', 'Season']);
            expect(new Set(saved.map(payload => payload.configurationJson)).size).toBe(1);
            expect(JSON.parse(saved[1].configurationJson)).toEqual(JSON.parse(layout));
            expect(mocks.triggerGlobalSync).not.toHaveBeenCalled();
        });

        it('copies only to the posters left picked, and updates the library when asked', async () => {
            mocks.confirm.mockResolvedValue(true);
            renderEditor();
            fireEvent.click(await screen.findByRole('button', { name: 'Copy layout…' }));
            const dialog = screen.getByRole('dialog');

            fireEvent.click(within(dialog).getByLabelText('Season posters'));
            fireEvent.click(within(dialog).getByRole('button', { name: 'Copy layout' }));

            await waitFor(() => expect(mocks.triggerGlobalSync).toHaveBeenCalled());
            expect(copiedTo().map(payload => payload.targetMediaType)).toEqual(['Movie', 'TvShow']);
        });

        it('deletes a template and leaves reverting its posters to the server', async () => {
            mocks.confirm.mockResolvedValue(true);
            renderEditor();
            fireEvent.click(await screen.findByRole('button', { name: /Delete & Revert/ }));

            await waitFor(() => expect(mocks.alert).toHaveBeenCalledWith('Template deleted. Posters are reverting in the background.'));
            expect(mocks.deleteTemplate).toHaveBeenCalledWith('movie-template', undefined);
            expect(mocks.triggerGlobalSync).not.toHaveBeenCalled();
        });

        it('cannot copy with nothing picked', async () => {
            renderEditor();
            fireEvent.click(await screen.findByRole('button', { name: 'Copy layout…' }));
            const dialog = screen.getByRole('dialog');

            fireEvent.click(within(dialog).getByLabelText('TV show posters'));
            fireEvent.click(within(dialog).getByLabelText('Season posters'));

            expect(within(dialog).getByRole('button', { name: 'Copy layout' })).toBeDisabled();
        });

        it('is not offered on the landscape episode canvas', async () => {
            mocks.getTemplateByMediaType.mockResolvedValue({ id: 'episode-template', targetMediaType: 'Episode', configurationJson: layout });
            renderEditor();
            await screen.findByRole('button', { name: 'Copy layout…' });

            fireEvent.change(screen.getByDisplayValue('Movie Poster (2:3)'), { target: { value: 'Episode' } });

            await waitFor(() => expect(screen.queryByRole('button', { name: 'Copy layout…' })).toBeNull());
        });
    });
});

