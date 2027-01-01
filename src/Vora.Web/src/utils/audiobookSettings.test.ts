import { beforeEach, describe, expect, it } from 'vitest';
import { audiobookSettingsStore, DEFAULT_AUDIOBOOK_SETTINGS, streamQualityOf } from './audiobookSettings';

const KEY = 'audiobook_player_settings';

beforeEach(() => {
    localStorage.clear();
    audiobookSettingsStore.reload();
});

describe('audiobookSettings', () => {
    it('starts on the original files with the rewind on', () => {
        expect(audiobookSettingsStore.get()).toEqual(DEFAULT_AUDIOBOOK_SETTINGS);
        expect(streamQualityOf('Original')).toBeUndefined();
        expect(streamQualityOf('DataSaver')).toBe('low');
    });

    it('keeps a change on this device', () => {
        audiobookSettingsStore.set({ quality: 'DataSaver' });
        audiobookSettingsStore.reload();
        expect(audiobookSettingsStore.get()).toEqual({ ...DEFAULT_AUDIOBOOK_SETTINGS, quality: 'DataSaver' });
    });

    it.each(['not json', 'null', '{"quality":"Loud"}'])('falls back to the defaults for %s', saved => {
        localStorage.setItem(KEY, saved);
        expect(audiobookSettingsStore.get()).toEqual(DEFAULT_AUDIOBOOK_SETTINGS);
    });
});
