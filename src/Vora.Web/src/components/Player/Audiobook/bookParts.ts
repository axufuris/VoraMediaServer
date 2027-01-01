import type { ElementTimeline } from '../engine/PlaybackEngine';

export interface BookPart {
    url: string;
    startSeconds: number;
    durationSeconds: number;
}

const END_SLACK = 0.05;

export class BookParts implements ElementTimeline {
    readonly duration: number;
    private readonly element: HTMLMediaElement;
    private readonly parts: BookPart[];
    private at = -1;
    private target: number | null = null;

    constructor(element: HTMLMediaElement, parts: BookPart[], lengthSeconds: number) {
        this.element = element;
        this.parts = parts;
        this.duration = lengthSeconds;
    }

    get position(): number {
        return this.target ?? this.parts[this.at].startSeconds + this.element.currentTime;
    }

    get isBetweenParts(): boolean {
        return this.target !== null || (this.element.ended && this.at < this.parts.length - 1);
    }

    seek(seconds: number): void {
        const wanted = Math.max(0, seconds);
        const index = Math.max(0, this.parts.findLastIndex(part => part.startSeconds <= wanted));
        if (index !== this.at) {
            this.at = index;
            this.target = wanted;
            this.element.src = this.parts[index].url;
        } else if (this.target !== null) {
            this.target = wanted;
        } else {
            this.element.currentTime = this.within(wanted);
        }
    }

    settle(): void {
        if (this.target === null) return;
        const wanted = this.target;
        this.target = null;
        const seconds = this.within(wanted);
        if (Math.abs(this.element.currentTime - seconds) > 0.25) this.element.currentTime = seconds;
    }

    next(): number | null {
        const part = this.parts[this.at + 1];
        if (!part) return null;
        this.seek(part.startSeconds);
        return part.startSeconds;
    }

    private within(seconds: number): number {
        const { startSeconds } = this.parts[this.at];
        const { duration } = this.element;
        const inside = Math.max(0, seconds - startSeconds);
        return Number.isFinite(duration) && duration > 0 ? Math.min(inside, Math.max(0, duration - END_SLACK)) : inside;
    }
}
