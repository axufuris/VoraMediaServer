import { useState, useEffect, useRef, type ChangeEvent } from 'react';
import { profileDeviceSettingsService } from '../../../api/Users/profileDeviceSettingsService';
import { useDialog } from '../../../dialogs';
import { StorageKeys } from '../../../utils/storageKeys';
import { detectAudioOutputChannels } from '../../../utils/hardwareScanner';
import { DEFAULT_PLAYER_KEY_STEPS, SKIP_STEP_CHOICES, VOLUME_STEP_CHOICES, readPlayerKeySteps } from '../../../utils/playerKeys';
import { BITRATE_CHOICES, RESOLUTION_CHOICES } from '../../../utils/playbackChoices';
import AudioSubtitleSection from './AudioSubtitleSection';
import { announcePlaybackPrefsChanged, onPlaybackPrefsChanged } from '../../../utils/playbackPrefsEvents';
import { playbackPrefsToSave, readAutoPlayTrailers, readContinueWatchingTiles, readTitleLogos, storePlaybackPrefs } from '../../../utils/playbackPrefs';
import { continueWatchingTilesOf } from '../../../utils/continueWatchingTiles';
import type { ContinueWatchingTiles } from '../../../api/Users/profileService';
import { errorDetail } from '../../../utils/apiError';
import DesktopPlayerSection from './DesktopPlayerSection';
import TrailerSection from './TrailerSection';
import TitleLogosSection from './TitleLogosSection';
import ContinueWatchingSection from './ContinueWatchingSection';
import Button from '../../../components/Client/Primitives/Button';

export default function PlaybackTab({ activeProfileId, serverId, onSaved }: { activeProfileId: string, serverId?: string, onSaved: () => void }) {
    const dialog = useDialog();
    const [clientBitrateLimit, setClientBitrateLimit] = useState(0);
    const [maxResolution, setMaxResolution] = useState(0);
    const [maxAudioChannels, setMaxAudioChannels] = useState(0);
    const [skipBackSeconds, setSkipBackSeconds] = useState(DEFAULT_PLAYER_KEY_STEPS.backSeconds);
    const [skipForwardSeconds, setSkipForwardSeconds] = useState(DEFAULT_PLAYER_KEY_STEPS.forwardSeconds);
    const [volumeStepPercent, setVolumeStepPercent] = useState(DEFAULT_PLAYER_KEY_STEPS.volumePercent);
    const [autoPlayTrailers, setAutoPlayTrailers] = useState(true);
    const [titleLogos, setTitleLogos] = useState(true);
    const [continueWatchingTiles, setContinueWatchingTiles] = useState<ContinueWatchingTiles>('Posters');
    const [detectedAudioChannels, setDetectedAudioChannels] = useState(detectAudioOutputChannels);
    const [saving, setSaving] = useState(false);
    const edited = useRef(false);
    const tilesPicked = useRef(false);

    useEffect(() => {
        const devices = navigator.mediaDevices;
        const refreshOutput = () => setDetectedAudioChannels(detectAudioOutputChannels());
        devices?.addEventListener('devicechange', refreshOutput);
        return () => devices?.removeEventListener('devicechange', refreshOutput);
    }, []);

    useEffect(() => {
        const showStored = () => {
            const deviceId = localStorage.getItem(StorageKeys.deviceId) || 'unknown';
            const savedPref = localStorage.getItem(StorageKeys.playbackPrefs(activeProfileId, deviceId));
            if (!savedPref) return;
            const keySteps = readPlayerKeySteps(activeProfileId, deviceId);
            queueMicrotask(() => {
                setSkipBackSeconds(keySteps.backSeconds);
                setSkipForwardSeconds(keySteps.forwardSeconds);
                setVolumeStepPercent(keySteps.volumePercent);
                setAutoPlayTrailers(readAutoPlayTrailers(activeProfileId, deviceId));
                setTitleLogos(readTitleLogos(activeProfileId, deviceId));
                setContinueWatchingTiles(readContinueWatchingTiles(activeProfileId, deviceId) ?? 'Posters');
                try {
                    const parsed = JSON.parse(savedPref);
                    if (parsed.bitrate) setClientBitrateLimit(parsed.bitrate);
                    if (parsed.maxResolution !== undefined) setMaxResolution(parsed.maxResolution);
                    if (parsed.maxAudioChannels !== undefined) setMaxAudioChannels(parsed.maxAudioChannels);
                } catch {
                    setClientBitrateLimit(parseInt(savedPref, 10) || 0);
                }
            });
        };

        showStored();
        return onPlaybackPrefsChanged(() => { if (!edited.current) showStored(); });
    }, [activeProfileId]);

    const pick = (set: (value: number) => void) => (event: ChangeEvent<HTMLSelectElement>) => {
        edited.current = true;
        set(parseInt(event.target.value, 10));
    };

    // A save that did not pick the tile style left the server's copy as it was,
    // which this page may not have had in hand: keep that, not the choice shown.
    const tilesOnServer = async (deviceId: string): Promise<ContinueWatchingTiles> => {
        try {
            const settings = await profileDeviceSettingsService.getPlaybackSettings(activeProfileId, deviceId, serverId);
            return continueWatchingTilesOf(settings.continueWatchingTiles);
        } catch {
            return readContinueWatchingTiles(activeProfileId, deviceId) ?? continueWatchingTiles;
        }
    };

    // A pick made while the save is on its way belongs to the next save.
    const save = async () => {
        const deviceId = localStorage.getItem(StorageKeys.deviceId) || 'unknown';
        const picked = tilesPicked.current;
        tilesPicked.current = false;
        const prefs = { bitrate: clientBitrateLimit, maxResolution, maxAudioChannels, skipBackSeconds, skipForwardSeconds, volumeStepPercent, autoPlayTrailers, titleLogos, continueWatchingTiles };

        setSaving(true);
        try {
            if (activeProfileId) {
                await profileDeviceSettingsService.saveClientSettings(activeProfileId, deviceId, { playbackPrefs: playbackPrefsToSave(prefs, picked) }, serverId);
            }
        } catch (error: unknown) {
            tilesPicked.current ||= picked;
            await dialog.alert(errorDetail(error, 'Could not save your playback settings'));
            return;
        } finally {
            setSaving(false);
        }

        const kept = picked ? prefs : { ...prefs, continueWatchingTiles: await tilesOnServer(deviceId) };
        storePlaybackPrefs(activeProfileId, deviceId, kept);
        if (!tilesPicked.current) setContinueWatchingTiles(kept.continueWatchingTiles);
        edited.current = tilesPicked.current;
        announcePlaybackPrefsChanged();
        onSaved();
    };

    return (
        <div className="space-y-6">
            <AudioSubtitleSection serverId={serverId} />

            <DesktopPlayerSection />

            <ContinueWatchingSection tiles={continueWatchingTiles} onChange={tiles => { edited.current = true; tilesPicked.current = true; setContinueWatchingTiles(tiles); }} />

            <TrailerSection on={autoPlayTrailers} onChange={on => { edited.current = true; setAutoPlayTrailers(on); }} />

            <TitleLogosSection on={titleLogos} onChange={on => { edited.current = true; setTitleLogos(on); }} />

            <section className="vora-card p-6">
                <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Bandwidth &amp; quality</h2>
                <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>Cap how much your device pulls per stream. Lower values help on mobile or slow connections.</p>
                <div className="grid grid-cols-1 gap-5 md:grid-cols-3">
                    <div>
                        <label className="mb-1.5 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Maximum bitrate</label>
                        <select value={clientBitrateLimit} onChange={pick(setClientBitrateLimit)} className="w-full cursor-pointer rounded-[var(--vora-shape-field)] p-2.5 text-sm outline-none" style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' }}>
                            {BITRATE_CHOICES.map(choice => <option key={choice.value} value={choice.value}>{choice.label}</option>)}
                        </select>
                    </div>
                    <div>
                        <label className="mb-1.5 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Maximum resolution</label>
                        <select value={maxResolution} onChange={pick(setMaxResolution)} className="w-full cursor-pointer rounded-[var(--vora-shape-field)] p-2.5 text-sm outline-none" style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' }}>
                            {RESOLUTION_CHOICES.map(choice => <option key={choice.value} value={choice.value}>{choice.label}</option>)}
                        </select>
                        <p className="mb-0 mt-2 text-xs" style={{ color: 'var(--vora-text-muted)' }}>Original keeps compatible video at its source resolution. Choose a limit to reduce resolution; codec, HDR and bandwidth requirements still apply.</p>
                    </div>
                    <div>
                        <label htmlFor="playback-audio-output" className="mb-1.5 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Audio output</label>
                        <select id="playback-audio-output" value={maxAudioChannels} onChange={pick(setMaxAudioChannels)} className="w-full cursor-pointer rounded-[var(--vora-shape-field)] p-2.5 text-sm outline-none" style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' }}>
                            <option value={0}>Automatic ({detectedAudioChannels} channels detected)</option>
                            <option value={2}>Stereo (2.0)</option>
                            <option value={6}>5.1 surround</option>
                            <option value={8}>7.1 surround</option>
                        </select>
                        <p className="mb-0 mt-2 text-xs" style={{ color: 'var(--vora-text-muted)' }}>Automatic uses the output your browser reports. Pick a layout to prefer audio tracks in that layout. Whether the server converts audio to match your pick depends on its streaming profile.</p>
                    </div>
                </div>
            </section>

            <section className="vora-card p-6">
                <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Skipping and keyboard</h2>
                <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>The skip buttons in every player, and the Left and Right keys, go back and forward by these. Space plays and pauses, and so does a click on the video. While a video plays, Up and Down change the volume. In the music, podcast and radio players, hold Shift with the arrow keys, because the arrows on their own move between the buttons there.</p>
                <div className="grid grid-cols-1 gap-5 md:grid-cols-3">
                    <div>
                        <label htmlFor="playback-skip-back" className="mb-1.5 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Skip back</label>
                        <select id="playback-skip-back" value={skipBackSeconds} onChange={pick(setSkipBackSeconds)} className="w-full cursor-pointer rounded-[var(--vora-shape-field)] p-2.5 text-sm outline-none" style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' }}>
                            {SKIP_STEP_CHOICES.map(seconds => <option key={seconds} value={seconds}>{seconds} seconds</option>)}
                        </select>
                    </div>
                    <div>
                        <label htmlFor="playback-skip-forward" className="mb-1.5 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Skip forward</label>
                        <select id="playback-skip-forward" value={skipForwardSeconds} onChange={pick(setSkipForwardSeconds)} className="w-full cursor-pointer rounded-[var(--vora-shape-field)] p-2.5 text-sm outline-none" style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' }}>
                            {SKIP_STEP_CHOICES.map(seconds => <option key={seconds} value={seconds}>{seconds} seconds</option>)}
                        </select>
                    </div>
                    <div>
                        <label htmlFor="playback-volume-step" className="mb-1.5 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Up and Down change volume by</label>
                        <select id="playback-volume-step" value={volumeStepPercent} onChange={pick(setVolumeStepPercent)} className="w-full cursor-pointer rounded-[var(--vora-shape-field)] p-2.5 text-sm outline-none" style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' }}>
                            {VOLUME_STEP_CHOICES.map(percent => <option key={percent} value={percent}>{percent}%</option>)}
                        </select>
                    </div>
                </div>
            </section>

            <div className="flex justify-end">
                <Button variant="primary" type="button" onClick={save} disabled={saving}>Save playback settings</Button>
            </div>
        </div>
    );
}
