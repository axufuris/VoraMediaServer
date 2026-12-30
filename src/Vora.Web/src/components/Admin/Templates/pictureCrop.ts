/** The screens the editor shows a picture's crop for, by width over height. */
export const CROP_SCREENS = [
    { label: 'TV', aspect: 16 / 9 },
    { label: 'Phone', aspect: 9 / 19.5 },
] as const;

const SAME_SHAPE = 0.02;

export const POSITION_LABELS: Record<string, string> = { center: 'Middle', left: 'Left', right: 'Right', top: 'Top', bottom: 'Bottom' };

/** The choices that move a picture of this shape on at least one screen. */
export function positionsThatMatter(aspect: number, wholePicture: boolean): string[] {
    const isWider = CROP_SCREENS.some(screen => aspect > screen.aspect + SAME_SHAPE);
    const isTaller = CROP_SCREENS.some(screen => aspect < screen.aspect - SAME_SHAPE);
    // A picture shown whole leaves room where a filling one is cut.
    const across = wholePicture ? isTaller : isWider;
    const down = wholePicture ? isWider : isTaller;
    return ['center', ...(across ? ['left', 'right'] : []), ...(down ? ['top', 'bottom'] : [])];
}

const share = (position: string, start: string, end: string) => position.includes(start) ? 0 : position.includes(end) ? 1 : 0.5;

/** The part of a filling picture a screen shows, in percent of the picture. */
export function visiblePart(aspect: number, screenAspect: number, position: string) {
    const width = Math.min(1, screenAspect / aspect) * 100;
    const height = Math.min(1, aspect / screenAspect) * 100;
    return {
        left: (100 - width) * share(position, 'left', 'right'),
        top: (100 - height) * share(position, 'top', 'bottom'),
        width,
        height,
    };
}
