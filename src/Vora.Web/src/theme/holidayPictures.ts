import type { LogoPicture } from './types';

const FILES = import.meta.glob<string>('../assets/holiday/*.svg', { eager: true, query: '?url', import: 'default' });

/** The pictures a template can put on the logo and beside its greeting. */
export const HOLIDAY_PICTURES: Record<LogoPicture, { label: string; url: string }> = {
    'santa-hat': { label: 'Santa hat', url: fileOf('santa-hat') },
    pumpkin: { label: 'Pumpkin', url: fileOf('pumpkin') },
    'easter-egg': { label: 'Easter egg', url: fileOf('easter-egg') },
    fireworks: { label: 'Fireworks', url: fileOf('fireworks') },
    shamrock: { label: 'Shamrock', url: fileOf('shamrock') },
    leaf: { label: 'Autumn leaf', url: fileOf('leaf') },
    heart: { label: 'Heart', url: fileOf('heart') },
    star: { label: 'Star', url: fileOf('star') },
};

function fileOf(picture: LogoPicture): string {
    return FILES[`../assets/holiday/${picture}.svg`];
}

/** Undefined for a picture this version does not have. */
export const holidayPictureUrl = (picture: LogoPicture | undefined): string | undefined => picture && HOLIDAY_PICTURES[picture]?.url;

/** Where a picture sits on the V, in the V's own 64 x 64 box: the hat on its left tip, anything else in its opening. */
export const logoPicturePlace = (picture: LogoPicture | undefined) => (picture === 'santa-hat' ? { size: 36, x: 14, y: 3 } : { size: 30, x: 32, y: 8 });
