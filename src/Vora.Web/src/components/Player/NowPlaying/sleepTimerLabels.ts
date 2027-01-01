export type SleepTimerUnit = 'track' | 'chapter';

export const endOfUnitLabel = (unit: SleepTimerUnit = 'track'): string => `End of ${unit}`;

export const afterUnitLabel = (unit: SleepTimerUnit = 'track'): string => `After current ${unit}`;

export const endOfCurrentUnitLabel = (unit: SleepTimerUnit = 'track'): string => `End of current ${unit}`;

export const END_OF_TRACK_LABEL = endOfUnitLabel();

export const AFTER_TRACK_LABEL = afterUnitLabel();

export const END_OF_CURRENT_TRACK_LABEL = endOfCurrentUnitLabel();
