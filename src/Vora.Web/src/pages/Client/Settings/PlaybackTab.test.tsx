import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import type { ReactElement } from 'react';
import PlaybackTab from './PlaybackTab';
import { DialogProvider } from '../../../dialogs';
import { profileDeviceSettingsService } from '../../../api/Users/profileDeviceSettingsService';
import { StorageKeys } from '../../../utils/storageKeys';
import { announcePlaybackPrefsChanged } from '../../../utils/playbackPrefsEvents';

vi.mock('../../../api/Users/profileDeviceSettingsService', () => ({
    profileDeviceSettingsService: { saveClientSettings: vi.fn().mockResolvedValue(undefined), getPlaybackSettings: vi.fn().mockRejectedValue(new Error('offline')) },
}));

vi.mock('../../../api/Users/profileService', () => ({
    profileService: {
        getMyTrackPreferences: vi.fn().mockResolvedValue({ preferHearingImpairedSubtitles: false, serverLanguage: 'eng', serverSubtitleMode: 'Smart' }),
    },
}));

vi.mock('../../../api/Voices/voiceService', () => ({ voiceService: { list: vi.fn().mockResolvedValue({ areReady: false, defaultVoice: 'heart', voices: [] }) } }));

const renderTab = (tab: ReactElement) => render(<DialogProvider>{tab}</DialogProvider>);

let outputChannels = 6;
const audioDevices = new EventTarget();

beforeEach(() => {
    localStorage.clear();
    vi.clearAllMocks();
    outputChannels = 6;
    vi.stubGlobal('AudioContext', class {
        destination = { maxChannelCount: outputChannels };
        close = () => Promise.resolve();
    });
    Object.defineProperty(navigator, 'mediaDevices', { configurable: true, value: audioDevices });
});

afterEach(() => {
    vi.unstubAllGlobals();
    Reflect.deleteProperty(navigator, 'mediaDevices');
});

it('shows the automatically detected speaker layout', () => {
    renderTab(<PlaybackTab activeProfileId="profile" onSaved={vi.fn()} />);
    expect(screen.getByRole('option', { name: 'Automatic (6 channels detected)' })).toBeInTheDocument();
    expect(screen.getByLabelText('Audio output')).toHaveValue('0');
});

it('saves a 5.1 override for this profile and device', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    const onSaved = vi.fn();
    renderTab(<PlaybackTab activeProfileId="profile" serverId="server" onSaved={onSaved} />);
    fireEvent.change(screen.getByLabelText('Audio output'), { target: { value: '6' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save playback settings' }));
    await waitFor(() => expect(onSaved).toHaveBeenCalledOnce());
    const saved = localStorage.getItem('playback_prefs_profile_device');
    expect(saved && JSON.parse(saved).maxAudioChannels).toBe(6);
    const { continueWatchingTiles, ...pinned } = JSON.parse(saved ?? '{}');
    expect(continueWatchingTiles).toBe('Posters');
    expect(profileDeviceSettingsService.saveClientSettings).toHaveBeenCalledWith('profile', 'device', { playbackPrefs: JSON.stringify(pinned) }, 'server');
});

it('offers the steps, back 10 seconds, forward 30 and 5% until changed', () => {
    renderTab(<PlaybackTab activeProfileId="profile" onSaved={vi.fn()} />);

    expect(screen.getByLabelText('Skip back')).toHaveValue('10');
    expect(screen.getByLabelText('Skip forward')).toHaveValue('30');
    expect(screen.getByLabelText('Up and Down change volume by')).toHaveValue('5');
});

it('saves the steps with the other playback settings and keeps the existing ones', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ bitrate: 20, maxResolution: 1080, maxAudioChannels: 2 }));
    const onSaved = vi.fn();
    renderTab(<PlaybackTab activeProfileId="profile" onSaved={onSaved} />);
    await waitFor(() => expect(screen.getByLabelText('Audio output')).toHaveValue('2'));

    fireEvent.change(screen.getByLabelText('Skip back'), { target: { value: '30' } });
    fireEvent.change(screen.getByLabelText('Skip forward'), { target: { value: '15' } });
    fireEvent.change(screen.getByLabelText('Up and Down change volume by'), { target: { value: '10' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save playback settings' }));
    await waitFor(() => expect(onSaved).toHaveBeenCalledOnce());

    const saved = JSON.parse(localStorage.getItem('playback_prefs_profile_device') ?? '{}');
    expect(saved).toEqual({ bitrate: 20, maxResolution: 1080, maxAudioChannels: 2, skipBackSeconds: 30, skipForwardSeconds: 15, volumeStepPercent: 10, autoPlayTrailers: true, titleLogos: true, continueWatchingTiles: 'Posters' });
    const { continueWatchingTiles, ...pinned } = saved;
    expect(continueWatchingTiles).toBe('Posters');
    expect(JSON.parse(vi.mocked(profileDeviceSettingsService.saveClientSettings).mock.calls[0][2].playbackPrefs ?? '{}')).toEqual(pinned);
});

it('sends the Continue Watching tiles only once they are picked here, so until then the device follows the server', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    const onSaved = vi.fn();
    renderTab(<PlaybackTab activeProfileId="profile" serverId="server" onSaved={onSaved} />);
    expect(screen.getByLabelText('Tiles')).toHaveValue('Posters');

    fireEvent.change(screen.getByLabelText('Tiles'), { target: { value: 'Wide' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save playback settings' }));
    await waitFor(() => expect(onSaved).toHaveBeenCalledOnce());

    const sent = vi.mocked(profileDeviceSettingsService.saveClientSettings).mock.calls[0][2].playbackPrefs;
    expect(JSON.parse(sent ?? '{}').continueWatchingTiles).toBe('Wide');
    expect(JSON.parse(localStorage.getItem('playback_prefs_profile_device') ?? '{}').continueWatchingTiles).toBe('Wide');

    fireEvent.change(screen.getByLabelText('Skip back'), { target: { value: '30' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save playback settings' }));
    await waitFor(() => expect(onSaved).toHaveBeenCalledTimes(2));

    expect(JSON.parse(vi.mocked(profileDeviceSettingsService.saveClientSettings).mock.calls[1][2].playbackPrefs ?? '{}')).not.toHaveProperty('continueWatchingTiles');
});

it('keeps the server\'s tile style after a save that did not pick one, not the choice it showed before the server answered', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    vi.mocked(profileDeviceSettingsService.getPlaybackSettings).mockResolvedValueOnce({
        bitrate: 0, maxResolution: 0, maxAudioChannels: 0, skipBackSeconds: 10, skipForwardSeconds: 30, volumeStepPercent: 5,
        soundOnClick: true, soundOnNavOpen: true, soundOnMove: true, confirmExit: true, autoPlayTrailers: true, continueWatchingTiles: 'Wide',
    });
    const onSaved = vi.fn();
    renderTab(<PlaybackTab activeProfileId="profile" serverId="server" onSaved={onSaved} />);
    expect(screen.getByLabelText('Tiles')).toHaveValue('Posters');

    fireEvent.change(screen.getByLabelText('Skip back'), { target: { value: '30' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save playback settings' }));
    await waitFor(() => expect(onSaved).toHaveBeenCalledOnce());

    expect(JSON.parse(localStorage.getItem('playback_prefs_profile_device') ?? '{}').continueWatchingTiles).toBe('Wide');
    expect(screen.getByLabelText('Tiles')).toHaveValue('Wide');
});

it('keeps a tile pick made while a save is on its way, and sends it with the next save', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    let finish: (() => void) | undefined;
    vi.mocked(profileDeviceSettingsService.saveClientSettings).mockImplementationOnce(() => new Promise<void>(resolve => { finish = () => resolve(); }));
    const onSaved = vi.fn();
    renderTab(<PlaybackTab activeProfileId="profile" serverId="server" onSaved={onSaved} />);

    fireEvent.change(screen.getByLabelText('Skip back'), { target: { value: '30' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save playback settings' }));
    await waitFor(() => expect(finish).toBeDefined());
    fireEvent.change(screen.getByLabelText('Tiles'), { target: { value: 'Wide' } });
    finish?.();
    await waitFor(() => expect(onSaved).toHaveBeenCalledOnce());

    expect(screen.getByLabelText('Tiles')).toHaveValue('Wide');
    expect(JSON.parse(localStorage.getItem('playback_prefs_profile_device') ?? '{}').continueWatchingTiles).toBe('Posters');

    fireEvent.click(screen.getByRole('button', { name: 'Save playback settings' }));
    await waitFor(() => expect(onSaved).toHaveBeenCalledTimes(2));
    expect(JSON.parse(vi.mocked(profileDeviceSettingsService.saveClientSettings).mock.calls[1][2].playbackPrefs ?? '{}').continueWatchingTiles).toBe('Wide');
});

it('shows wide tiles when the server says this device draws them', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ bitrate: 0, maxResolution: 0, maxAudioChannels: 0, skipBackSeconds: 10, skipForwardSeconds: 30, volumeStepPercent: 5, autoPlayTrailers: true, continueWatchingTiles: 'Wide' }));
    renderTab(<PlaybackTab activeProfileId="profile" onSaved={vi.fn()} />);

    await waitFor(() => expect(screen.getByLabelText('Tiles')).toHaveValue('Wide'));
});

it('saves trailers switched off for this profile and device with the other playback settings', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    const onSaved = vi.fn();
    renderTab(<PlaybackTab activeProfileId="profile" serverId="server" onSaved={onSaved} />);
    expect(screen.getByLabelText('Auto-play trailers')).toBeChecked();

    fireEvent.click(screen.getByLabelText('Auto-play trailers'));
    fireEvent.click(screen.getByRole('button', { name: 'Save playback settings' }));
    await waitFor(() => expect(onSaved).toHaveBeenCalledOnce());

    const sent = vi.mocked(profileDeviceSettingsService.saveClientSettings).mock.calls[0][2].playbackPrefs;
    expect(JSON.parse(sent ?? '{}').autoPlayTrailers).toBe(false);
    expect(JSON.parse(localStorage.getItem('playback_prefs_profile_device') ?? '{}').autoPlayTrailers).toBe(false);
});

it('saves title logos switched off for this profile and device, and shows them off when the server says so', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    const onSaved = vi.fn();
    renderTab(<PlaybackTab activeProfileId="profile" serverId="server" onSaved={onSaved} />);
    expect(screen.getByLabelText('Show title logos')).toBeChecked();

    fireEvent.click(screen.getByLabelText('Show title logos'));
    fireEvent.click(screen.getByRole('button', { name: 'Save playback settings' }));
    await waitFor(() => expect(onSaved).toHaveBeenCalledOnce());

    const sent = vi.mocked(profileDeviceSettingsService.saveClientSettings).mock.calls[0][2].playbackPrefs;
    expect(JSON.parse(sent ?? '{}').titleLogos).toBe(false);
    expect(JSON.parse(localStorage.getItem('playback_prefs_profile_device') ?? '{}').titleLogos).toBe(false);
});

it('shows trailers off when the server says this device has them off', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ bitrate: 0, maxResolution: 0, maxAudioChannels: 0, skipBackSeconds: 10, skipForwardSeconds: 30, volumeStepPercent: 5, autoPlayTrailers: false }));
    renderTab(<PlaybackTab activeProfileId="profile" onSaved={vi.fn()} />);

    await waitFor(() => expect(screen.getByLabelText('Auto-play trailers')).not.toBeChecked());
});

it('shows the saved steps when the tab opens', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ skipBackSeconds: 5, skipForwardSeconds: 15, volumeStepPercent: 2 }));
    renderTab(<PlaybackTab activeProfileId="profile" onSaved={vi.fn()} />);

    await waitFor(() => expect(screen.getByLabelText('Skip back')).toHaveValue('5'));
    expect(screen.getByLabelText('Skip forward')).toHaveValue('15');
    expect(screen.getByLabelText('Up and Down change volume by')).toHaveValue('2');
});

it('sends only the playback settings, so a save never carries the Live TV preferences', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    renderTab(<PlaybackTab activeProfileId="profile" serverId="server" onSaved={vi.fn()} />);
    fireEvent.click(screen.getByRole('button', { name: 'Save playback settings' }));

    await waitFor(() => expect(profileDeviceSettingsService.saveClientSettings).toHaveBeenCalled());
    const blobs = vi.mocked(profileDeviceSettingsService.saveClientSettings).mock.calls[0][2];
    expect(Object.keys(blobs)).toEqual(['playbackPrefs']);
});

it('says so when the server cannot be reached, and keeps what this device had', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ bitrate: 20, maxResolution: 1080, maxAudioChannels: 2, skipBackSeconds: 10, skipForwardSeconds: 30, volumeStepPercent: 5 }));
    vi.mocked(profileDeviceSettingsService.saveClientSettings).mockRejectedValueOnce(new Error('offline'));
    const onSaved = vi.fn();
    renderTab(<PlaybackTab activeProfileId="profile" serverId="server" onSaved={onSaved} />);
    await waitFor(() => expect(screen.getByLabelText('Audio output')).toHaveValue('2'));

    fireEvent.change(screen.getByLabelText('Audio output'), { target: { value: '8' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save playback settings' }));

    expect(await screen.findByText('Could not save your playback settings: offline')).toBeInTheDocument();
    expect(onSaved).not.toHaveBeenCalled();
    expect(JSON.parse(localStorage.getItem('playback_prefs_profile_device') ?? '{}').maxAudioChannels).toBe(2);
});

it('follows the settings when the server changes them, until something has been edited', async () => {
    localStorage.setItem(StorageKeys.deviceId, 'device');
    localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ bitrate: 0, maxResolution: 0, maxAudioChannels: 0, skipBackSeconds: 10, skipForwardSeconds: 30, volumeStepPercent: 5 }));
    renderTab(<PlaybackTab activeProfileId="profile" onSaved={vi.fn()} />);

    localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ bitrate: 0, maxResolution: 0, maxAudioChannels: 0, skipBackSeconds: 30, skipForwardSeconds: 5, volumeStepPercent: 5 }));
    announcePlaybackPrefsChanged();
    await waitFor(() => expect(screen.getByLabelText('Skip back')).toHaveValue('30'));
    expect(screen.getByLabelText('Skip forward')).toHaveValue('5');

    fireEvent.change(screen.getByLabelText('Up and Down change volume by'), { target: { value: '10' } });
    localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ bitrate: 0, maxResolution: 0, maxAudioChannels: 0, skipBackSeconds: 5, skipForwardSeconds: 10, volumeStepPercent: 2 }));
    announcePlaybackPrefsChanged();
    await Promise.resolve();
    expect(screen.getByLabelText('Skip back')).toHaveValue('30');
    expect(screen.getByLabelText('Skip forward')).toHaveValue('5');
    expect(screen.getByLabelText('Up and Down change volume by')).toHaveValue('10');
});

it('refreshes automatic detection after an output-device change', async () => {
    renderTab(<PlaybackTab activeProfileId="profile" onSaved={vi.fn()} />);
    outputChannels = 2;
    audioDevices.dispatchEvent(new Event('devicechange'));
    await waitFor(() => expect(screen.getByRole('option', { name: 'Automatic (2 channels detected)' })).toBeInTheDocument());
});
