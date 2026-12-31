import type { ThemeManifest } from '../types';

export const voraDark: ThemeManifest = {
    id: 'vora-dark',
    name: 'Vora Dark',
    version: '1.0.0',
    author: 'Vora',
    description: 'Cool zinc neutrals with a brighter amber accent.',

    tokens: {
        colors: {
            bgCanvas: '#09090b',
            bgSurface: '#18181b',
            bgRaised: '#27272a',
            bgSunken: '#0a0a0a',
            bgOverlay: 'rgba(0, 0, 0, 0.7)',

            borderSubtle: '#27272a',
            borderStrong: '#3f3f46',
            borderFocus: '#f59e0b',

            textPrimary: '#fafafa',
            textSecondary: '#d4d4d8',
            textMuted: '#71717a',
            textDisabled: '#52525b',
            textInverse: '#09090b',

            accent500: '#f59e0b',
            accentHover: '#fbbf24',
            accentActive: '#fcd34d',
            accentSoft: 'rgba(245, 158, 11, 0.15)',
            accentSoftHover: 'rgba(245, 158, 11, 0.25)',
            accentText: '#fcd34d',
            accentContrast: '#09090b',

            success500: '#22c55e',
            successSoft: 'rgba(34, 197, 94, 0.15)',
            successText: '#86efac',

            warning500: '#eab308',
            warningSoft: 'rgba(234, 179, 8, 0.15)',
            warningText: '#fde047',

            danger500: '#ef4444',
            dangerSoft: 'rgba(239, 68, 68, 0.15)',
            dangerText: '#fca5a5',

            info500: '#0ea5e9',
            infoSoft: 'rgba(14, 165, 233, 0.15)',
            infoText: '#7dd3fc',
        },

        typography: {
            fontSans: '"Inter", ui-sans-serif, system-ui, -apple-system, "Segoe UI", Roboto, sans-serif',
            fontMono: '"JetBrains Mono", ui-monospace, "SF Mono", Menlo, monospace',
        },

        radii: {
            sm: '4px',
            md: '6px',
            lg: '10px',
            xl: '14px',
            pill: '9999px',
        },

        shadows: {
            sm: '0 1px 2px rgba(0, 0, 0, 0.4), 0 1px 2px rgba(0, 0, 0, 0.3)',
            md: '0 4px 8px rgba(0, 0, 0, 0.5), 0 2px 4px rgba(0, 0, 0, 0.4)',
            lg: '0 12px 24px rgba(0, 0, 0, 0.6), 0 4px 8px rgba(0, 0, 0, 0.5)',
            overlay: '0 24px 48px rgba(0, 0, 0, 0.8)',
        },

        motion: {
            durationFast: '150ms',
            durationMed: '200ms',
            easeOut: 'cubic-bezier(0.2, 0.0, 0.0, 1)',
        },

        layout: {
            topbarHeight: '56px',
            sidebarWidth: '240px',
            sidebarRailWidth: '64px',
        },

        misc: {
            skeletonShimmer: '#27272a',
            accentFocusRing: 'rgba(245, 158, 11, 0.25)',
        },
    },

    style: {
        tabs: { style: 'underline' },
    },
};
