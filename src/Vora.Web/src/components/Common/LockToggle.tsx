import IconButton from '../Client/Primitives/IconButton';

export function LockIcon({ locked }: { locked: boolean }) {
    return (
        <span className={`block rounded p-1.5 transition-colors ${locked ? 'bg-[var(--vora-accent-500)]/20 text-[var(--vora-accent-500)]' : 'bg-[var(--vora-bg-sunken)] text-[var(--vora-text-muted)] hover:text-[var(--vora-text-secondary)]'}`}>
            {locked ? (
                <svg aria-hidden="true" className="h-4 w-4" fill="currentColor" viewBox="0 0 20 20"><path fillRule="evenodd" d="M5 9V7a5 5 0 0110 0v2a2 2 0 012 2v5a2 2 0 01-2 2H5a2 2 0 01-2-2v-5a2 2 0 012-2zm8-2v2H7V7a3 3 0 016 0z" clipRule="evenodd" /></svg>
            ) : (
                <svg aria-hidden="true" className="h-4 w-4" fill="currentColor" viewBox="0 0 20 20"><path d="M10 2a5 5 0 00-5 5v2a2 2 0 00-2 2v5a2 2 0 002 2h10a2 2 0 002-2v-5a2 2 0 00-2-2H7V7a3 3 0 015.905-.75 1 1 0 001.937-.5A5.002 5.002 0 0010 2z" /></svg>
            )}
        </span>
    );
}

export default function LockToggle({ label, locked, onToggle }: { label: string; locked: boolean; onToggle: () => void }) {
    return (
        <IconButton shape="square" type="button" className="p-1" aria-pressed={locked} aria-label={`Lock ${label}`} title={locked ? 'Locked: scans and online sources leave it alone' : 'Not locked'} onClick={onToggle}>
            <LockIcon locked={locked} />
        </IconButton>
    );
}
