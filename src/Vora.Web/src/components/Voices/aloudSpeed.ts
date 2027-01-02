import type { VoraVoices } from './useVoraVoices';

export const ALOUD_SPEEDS = [0.75, 1, 1.25, 1.5, 1.75, 2];
export const NORMAL_SPEED = 1;

interface SavedSpeed {
    ownSpeed?: number;
    speed?: number;
}

const offered = (speed?: number | null) => ALOUD_SPEEDS.find(each => each === speed);

export const profileSpeed = (vora?: VoraVoices): number => offered(vora?.list.inUse?.speed) ?? NORMAL_SPEED;

/**
 * The speed picked on this device, if any. `speed` is how it was kept before profiles had one:
 * a 1 there was saved along with every other choice, so it says nothing.
 */
export const ownSpeed = (saved?: SavedSpeed | null): number | undefined =>
    offered(saved?.ownSpeed) ?? (saved?.speed === NORMAL_SPEED ? undefined : offered(saved?.speed));

/** What to keep for a pick: nothing when it is the profile's own speed, so that the device follows it again. */
export const keptSpeed = (picked: number, usual: number): number | undefined => picked === usual ? undefined : picked;
