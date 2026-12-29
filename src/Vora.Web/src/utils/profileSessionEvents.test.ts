import { afterEach, describe, expect, it, vi } from 'vitest';
import { announceProfileLeft, onProfileLeft } from './profileSessionEvents';

const tokenFor = (profileId: string) => `head.${btoa(JSON.stringify({ sub: profileId }))}.sig`;

const storage = (key: string | null, oldValue: string | null, newValue: string | null) =>
    window.dispatchEvent(new StorageEvent('storage', { key, oldValue, newValue }));

let stop = () => { };
afterEach(() => stop());

describe('profileSessionEvents', () => {
    it('tells listeners when this tab leaves the profile, until they stop listening', () => {
        const listener = vi.fn();
        stop = onProfileLeft(listener);

        announceProfileLeft();
        expect(listener).toHaveBeenCalledTimes(1);

        stop();
        announceProfileLeft();
        expect(listener).toHaveBeenCalledTimes(1);
    });

    it('hears another tab switching to another profile or signing out, not a new token for the same profile', () => {
        const listener = vi.fn();
        stop = onProfileLeft(listener);

        storage('profile_token', tokenFor('a'), tokenFor('a'));
        storage('theme', null, 'dark');
        expect(listener).not.toHaveBeenCalled();

        storage('profile_token', tokenFor('a'), tokenFor('b'));
        storage('profile_token', tokenFor('b'), null);
        storage(null, null, null);
        expect(listener).toHaveBeenCalledTimes(3);
    });
});
