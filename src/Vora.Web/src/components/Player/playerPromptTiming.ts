import type { SkipPrompt } from './usePlaybackController';

export const SKIP_PROMPT_SHOWN_MS = 10_000;
export const UP_NEXT_MINIMUM_MS = 10_000;

export function skipPromptKey(prompt: SkipPrompt | null, commercialId: string | null): string | null {
    if (commercialId) return `commercial:${commercialId}`;
    if (!prompt) return null;
    return prompt.kind === 'credits-to-end' ? prompt.kind : `${prompt.kind}:${prompt.target.toFixed(2)}`;
}

export function skipPromptVisible(msSinceShown: number, controlsVisible: boolean): boolean {
    return controlsVisible || msSinceShown < SKIP_PROMPT_SHOWN_MS;
}

export const SKIP_PROMPT_REST_BOTTOM = '8rem';
const SKIP_PROMPT_GAP_REM = 1;

export function skipPromptBottom(controlsVisible: boolean, controlsHeightPx: number): string {
    if (!controlsVisible || controlsHeightPx <= 0) return SKIP_PROMPT_REST_BOTTOM;
    return `max(${SKIP_PROMPT_REST_BOTTOM}, calc(${Math.ceil(controlsHeightPx)}px + ${SKIP_PROMPT_GAP_REM}rem))`;
}

export function upNextCountdownSeconds(secondsLeft: number, msSinceShown: number): number {
    return Math.max(secondsLeft, (UP_NEXT_MINIMUM_MS - msSinceShown) / 1000, 0);
}

export function upNextStartsNow(finished: boolean, msSinceShown: number): boolean {
    return finished && msSinceShown >= UP_NEXT_MINIMUM_MS;
}
