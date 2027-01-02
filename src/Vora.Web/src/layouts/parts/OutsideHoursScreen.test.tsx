import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render } from '@testing-library/react';
import { PlayerContext, type PlayerContextType } from '../../contexts/usePlayer';
import { serverVault } from '../../utils/serverVault';
import OutsideHoursScreen from './OutsideHoursScreen';

const show = (playingFrom: string | undefined, serverId?: string) => {
    const closePlayer = vi.fn();
    const player = { currentMedia: { id: 'song', title: 'Low Tide', streamUrl: '/song', serverId: playingFrom }, closePlayer } as Partial<PlayerContextType> as PlayerContextType;
    render(<PlayerContext.Provider value={player}><OutsideHoursScreen serverId={serverId} onSwitchProfile={vi.fn()} /></PlayerContext.Provider>);
    return closePlayer;
};

describe('OutsideHoursScreen', () => {
    beforeEach(() => { vi.spyOn(serverVault, 'getActiveServer').mockReturnValue({ id: 'home' } as ReturnType<typeof serverVault.getActiveServer>); });
    afterEach(() => { vi.restoreAllMocks(); });

    it('closes what plays from this server, whether or not the page names it', () => {
        expect(show('home')).toHaveBeenCalled();
        expect(show(undefined, 'home')).toHaveBeenCalled();
        expect(show(undefined)).toHaveBeenCalled();
    });

    it('leaves what plays from another server alone', () => {
        expect(show('cabin')).not.toHaveBeenCalled();
        expect(show('home', 'cabin')).not.toHaveBeenCalled();
    });
});
