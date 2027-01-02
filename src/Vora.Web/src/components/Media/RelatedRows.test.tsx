import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, useLocation } from 'react-router-dom';
import RelatedRows from './RelatedRows';
import type { RelatedRow } from '../../api/Media/mediaService';

const getRelated = vi.hoisted(() => vi.fn<(id: string, serverId?: string) => Promise<RelatedRow[]>>());
vi.mock('../../api/Media/mediaService', () => ({ mediaService: { getRelated: (id: string, serverId?: string) => getRelated(id, serverId) } }));
vi.mock('./ItemMenu/useMediaMenuTrigger', () => ({ useMediaMenuOpener: () => null }));

const rows: RelatedRow[] = [
    { kind: 'Collection', title: 'More in The Dark Knight Collection', collectionId: 'batman', items: [{ id: 'begins', title: 'Batman Begins', type: 'Movie', releaseDate: '2005-06-15' }] },
    { kind: 'Similar', title: 'Similar Movies', items: [{ id: 'heat', title: 'Heat', type: 'Movie' }] },
];

function Address() {
    return <output data-testid="address">{useLocation().pathname}</output>;
}

const page = (titleId: string, serverId?: string) => (
    <MemoryRouter><RelatedRows titleId={titleId} serverId={serverId} /><Address /></MemoryRouter>
);

beforeEach(() => { getRelated.mockReset().mockResolvedValue(rows); });

describe('RelatedRows', () => {
    it('lists each row and opens the title picked', async () => {
        render(page('dark-knight', 'srv'));

        expect(await screen.findByText('More in The Dark Knight Collection')).toBeInTheDocument();
        expect(screen.getByText('Similar Movies')).toBeInTheDocument();
        fireEvent.click(screen.getByText('Batman Begins'));

        expect(screen.getByTestId('address')).toHaveTextContent('/server/srv/media/begins');
    });

    it('has nothing to view all of when the row shows the whole collection', async () => {
        render(page('dark-knight'));

        expect(await screen.findByText('Batman Begins')).toBeInTheDocument();
        expect(screen.queryByText(/View all/)).toBeNull();
    });

    it('opens a collection that holds more than its row, and similar titles have nothing more to open', async () => {
        getRelated.mockResolvedValue([{ ...rows[0], hasMore: true }, rows[1]]);
        render(page('dark-knight'));

        fireEvent.click(await screen.findByText(/View all/));

        expect(screen.getByTestId('address')).toHaveTextContent('/collection/batman');
    });

    it('shows nothing when the server has no such rows', async () => {
        getRelated.mockRejectedValue(new Error('404'));
        const { container } = render(page('dark-knight'));
        await waitFor(() => expect(getRelated).toHaveBeenCalled());

        expect(container.querySelector('section')).toBeNull();
    });
});
