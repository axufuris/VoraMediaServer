import type { ReactNode } from 'react';

function Icon({ children }: { children: ReactNode }) {
    return (
        <svg aria-hidden="true" width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
            {children}
        </svg>
    );
}

export const PagesIcon = () => <Icon><path d="M12 5v15M12 5c-2-1.5-5-2-9-2v15c4 0 7 .5 9 2 2-1.5 5-2 9-2V3c-4 0-7 .5-9 2z" /></Icon>;
export const HelpIcon = () => <Icon><path d="M9 9a3 3 0 1 1 4.2 2.75c-.8.35-1.2 1-1.2 1.75v.5M12 17.5h.01" /><circle cx="12" cy="12" r="10" /></Icon>;
export const FullScreenIcon = () => <Icon><path d="M8 3H3v5M16 3h5v5M8 21H3v-5M16 21h5v-5" /></Icon>;
export const LeftIcon = () => <Icon><path d="M15 18l-6-6 6-6" /></Icon>;
export const RightIcon = () => <Icon><path d="M9 18l6-6-6-6" /></Icon>;
export const ZoomInIcon = () => <Icon><circle cx="11" cy="11" r="7" /><path d="M21 21l-4.5-4.5M8 11h6M11 8v6" /></Icon>;
export const ZoomOutIcon = () => <Icon><circle cx="11" cy="11" r="7" /><path d="M21 21l-4.5-4.5M8 11h6" /></Icon>;
export const ReadAloudIcon = () => <Icon><path d="M4 9v6h4l5 4V5L8 9zM16.5 8.5a5 5 0 0 1 0 7M19.5 5.5a9 9 0 0 1 0 13" /></Icon>;
export const GuidedIcon = () => <Icon><path d="M4 3h16v18H4zM4 11h16M13 11v10" /></Icon>;
