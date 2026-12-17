import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import MusicLikesView from './MusicLikesView';
import type { PlayableMedia } from '../../../../contexts/usePlayer';

vi.mock('../../../../components/Collections/AddToPlaylistButton', () => ({ default: () => null }));
vi.mock('../../../../utils/serverVault', () => ({ serverVault: { getServer: () => ({ id: 's1', url: 'https://vora.test' }), getActiveServer: () => ({ id: 's1', url: 'https://vora.test' }) } }));

describe('MusicLikesView', () => {
    it('plays each liked song under its own artist and album', () => {
        const playQueue = vi.fn<(items: PlayableMedia[], startIndex: number) => void>();
        render(
            <MusicLikesView
                likedTracks={[
                    { id: 't1', title: 'Dammit', artist: 'blink-182', albumTitle: 'Dude Ranch', trackNumber: 1, isLiked: true },
                    { id: 't2', title: 'Loose', trackNumber: 2, isLiked: true },
                ]}
                likedCount={2}
                serverId="s1"
                isShuffled={false}
                toggleShuffle={vi.fn()}
                playQueue={playQueue}
                onUnlike={vi.fn()}
                formatDuration={() => '3:00'}
            />,
        );

        fireEvent.click(screen.getByRole('button', { name: 'Play' }));

        const [items] = playQueue.mock.calls[0];
        expect(items[0]).toMatchObject({ subtitle: 'blink-182 — Dude Ranch', artist: 'blink-182', album: 'Dude Ranch' });
        expect(items[1]).toMatchObject({ subtitle: 'Liked Songs', artist: '', album: '' });
    });
});
