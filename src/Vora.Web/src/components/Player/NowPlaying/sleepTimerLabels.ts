export type SleepTimerUnit = 'track' | 'episode';

export const STOPPING_LABEL = 'Stopping…';

export const endOfTrackLabel = (unit: SleepTimerUnit): string => unit === 'episode' ? 'End of episode' : 'End of track';

export const afterTrackLabel = (unit: SleepTimerUnit): string => unit === 'episode' ? 'After current episode' : 'After current track';

export const endOfCurrentTrackLabel = (unit: SleepTimerUnit): string => unit === 'episode' ? 'End of current episode' : 'End of current track';
