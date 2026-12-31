import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import type { IptvChannelVM } from '../../api/Iptv/iptvAdminService';
import IptvChannelsModal from './IptvChannelsModal';

const channel = (n: number) => ({
    id: `c${n}`,
    name: `Channel ${String(n).padStart(4, '0')}`,
    groupTitle: n === 999 ? 'Sports' : 'General',
    isHiddenByAdmin: false,
}) as IptvChannelVM;

const channels = Array.from({ length: 1000 }, (_, i) => channel(999 - i));

const open = () => render(<IptvChannelsModal isOpen onClose={vi.fn()} playlistName="Big" channels={channels} onChannelToggled={vi.fn()} />);
const rows = () => screen.queryAllByText(/^Channel \d{4}$/).map(row => row.textContent);

describe('IptvChannelsModal', () => {
    it('draws the first rows by name, and more as the list is scrolled', () => {
        open();
        expect(rows()).toHaveLength(100);
        expect(rows()[0]).toBe('Channel 0000');

        // jsdom has no layout: with a height and nothing below it, the list is at its end.
        Object.defineProperty(screen.getByTestId('channel-rows'), 'clientHeight', { value: 500 });
        fireEvent.scroll(screen.getByTestId('channel-rows'));

        expect(rows()).toHaveLength(200);
        expect(rows()[199]).toBe('Channel 0199');
    });

    it('searches every channel, not only the ones drawn', () => {
        open();

        fireEvent.change(screen.getByPlaceholderText(/Search channels/), { target: { value: 'sports' } });

        expect(rows()).toEqual(['Channel 0999']);
    });
});
