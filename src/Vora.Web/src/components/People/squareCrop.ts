import type { PictureCrop } from '../../api/Media/videoPeopleService';

export interface PictureSize {
    width: number;
    height: number;
}

export const MAX_ZOOM = 5;

const within = (value: number, size: number): number => Math.min(Math.max(value, 0), Math.max(1 - size, 0));

export function squareCrop({ width, height }: PictureSize, zoom: number, from?: PictureCrop): PictureCrop {
    const side = Math.min(width, height) / Math.min(Math.max(zoom, 1), MAX_ZOOM);
    const size = { width: side / width, height: side / height };
    const centre = from ? { x: from.x + from.width / 2, y: from.y + from.height / 2 } : { x: 0.5, y: 0.5 };
    return { x: within(centre.x - size.width / 2, size.width), y: within(centre.y - size.height / 2, size.height), ...size };
}

export const movedCrop = (crop: PictureCrop, right: number, down: number): PictureCrop => ({
    ...crop,
    x: within(crop.x - right * crop.width, crop.width),
    y: within(crop.y - down * crop.height, crop.height),
});
