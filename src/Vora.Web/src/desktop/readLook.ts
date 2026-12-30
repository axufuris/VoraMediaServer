import type { DesktopLook } from './desktopBridge';

interface LookReader {
    /** The color the browser resolves the token to. */
    color(name: string): string;
    /** The token as it was set, or empty when the template leaves it out. */
    variable(name: string): string;
    /** In pixels. */
    radius(name: string): number;
}

const LARGEST_RADIUS = 9999;

/** Reads the look on screen through a hidden element, so every calc() and fallback in the stylesheet counts. */
export function readLook<T>(element: HTMLElement, read: (reader: LookReader) => T): T {
    const probe = document.createElement('span');
    probe.setAttribute('data-vora-client', '');
    probe.hidden = true;
    element.appendChild(probe);
    try {
        return read({
            color: name => {
                probe.style.color = `var(--vora-${name})`;
                return getComputedStyle(probe).color;
            },
            variable: name => getComputedStyle(probe).getPropertyValue(`--vora-${name}`).trim(),
            radius: name => {
                probe.style.borderRadius = `var(--vora-${name})`;
                const size = parseFloat(getComputedStyle(probe).borderTopLeftRadius);
                return Number.isFinite(size) ? Math.max(0, Math.min(LARGEST_RADIUS, size)) : 0;
            },
        });
    } finally {
        probe.remove();
    }
}

const channel = (value: number) => Math.max(0, Math.min(255, Math.round(value))).toString(16).padStart(2, '0');

/** `#rrggbb`, or empty for a color it can't read. A see-through color is laid over `under` when that is given. */
export function cssColorToHex(color: string, under?: string): string {
    const trimmed = color.trim();
    const match = trimmed.match(/^rgba?\(\s*([\d.]+)[\s,]+([\d.]+)[\s,]+([\d.]+)(?:[\s,/]+([\d.]+))?/i);
    if (!match) return /^#[0-9a-f]{6}$/i.test(trimmed) ? trimmed.toLowerCase() : '';
    const back = under?.match(/^#(..)(..)(..)$/)?.slice(1).map(part => parseInt(part, 16));
    const opacity = back && match[4] !== undefined ? Number(match[4]) : 1;
    return `#${[1, 2, 3].map(index => channel(Number(match[index]) * opacity + (back?.[index - 1] ?? 0) * (1 - opacity))).join('')}`;
}

/** What the desktop app's own pages need to look like the web client. */
export function readDesktopLook(element: HTMLElement): DesktopLook {
    return readLook(element, ({ color, variable, radius }) => {
        const own = (name: string) => (variable(name) ? color(name) : undefined);
        return {
            colors: {
                canvas: color('bg-canvas'),
                surface: color('bg-surface'),
                raised: color('bg-raised'),
                sunken: color('bg-sunken'),
                borderSubtle: color('border-subtle'),
                borderStrong: color('border-strong'),
                borderFocus: color('border-focus'),
                text: color('text-primary'),
                textSecondary: color('text-secondary'),
                textMuted: color('text-muted'),
                accent: color('accent-500'),
                accentHover: color('accent-hover'),
                accentSoft: color('accent-soft'),
                accentContrast: color('accent-contrast'),
                warningSoft: color('warning-soft'),
                warningText: color('warning-text'),
                dangerText: color('danger-text'),
            },
            button: { fill: own('button-fill'), text: own('button-text'), border: own('button-border') },
            radii: { button: radius('shape-button'), field: radius('shape-field'), callout: radius('radius-md'), panel: radius('radius-lg') },
        };
    });
}
