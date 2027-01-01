import type { ReactNode } from 'react';

function Icon({ children }: { children: ReactNode }) {
    return (
        <svg aria-hidden="true" width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
            {children}
        </svg>
    );
}

export const ContentsIcon = () => <Icon><path d="M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01" /></Icon>;
export const NotesIcon = () => <Icon><path d="M12 20h9M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4z" /></Icon>;
export const BookmarkIcon = ({ filled }: { filled: boolean }) => <Icon><path d="M6 3h12v18l-6-4.5L6 21z" fill={filled ? 'currentColor' : 'none'} /></Icon>;
export const SearchIcon = () => <Icon><circle cx="11" cy="11" r="7" /><path d="M21 21l-4.5-4.5" /></Icon>;
export const LookIcon = () => <Icon><path d="M2 19L8 5l6 14M4 14.5h8M15.5 19l3.25-8L22 19M16.5 16.5h4.5" /></Icon>;
export const RecapIcon = () => <Icon><path d="M3 12a9 9 0 1 0 3-6.7L3 8M3 3v5h5M12 7v5l3.5 2" /></Icon>;
export const HelpIcon = () => <Icon><path d="M9 9a3 3 0 1 1 4.2 2.75c-.8.35-1.2 1-1.2 1.75v.5M12 17.5h.01" /><circle cx="12" cy="12" r="10" /></Icon>;
export const FullScreenIcon = () => <Icon><path d="M8 3H3v5M16 3h5v5M8 21H3v-5M16 21h5v-5" /></Icon>;
export const LeftIcon = () => <Icon><path d="M15 18l-6-6 6-6" /></Icon>;
export const RightIcon = () => <Icon><path d="M9 18l6-6-6-6" /></Icon>;
