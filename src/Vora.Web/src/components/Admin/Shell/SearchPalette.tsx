import { useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { useModalEscape } from '../../../hooks/useModalEscape';
import { useFocusReturn, useFocusTrap } from '../../../hooks/useModalFocus';
import { Icons, resolveAdminPath } from './adminNavData';
import { searchAdmin, type AdminSearchEntry } from './adminSearch';

interface SearchPaletteProps {
    isOpen: boolean;
    onClose: () => void;
}

export default function SearchPalette({ isOpen, onClose }: SearchPaletteProps) {
    const navigate = useNavigate();
    const { serverId } = useParams<{ serverId?: string }>();
    const [query, setQuery] = useState('');
    const [selectedIndex, setSelectedIndex] = useState(0);
    const inputRef = useRef<HTMLInputElement>(null);
    const cardRef = useRef<HTMLDivElement>(null);
    useModalEscape(cardRef, isOpen, onClose);
    useFocusTrap(cardRef, isOpen);
    useFocusReturn(isOpen);

    // Reset state on open; focus the input.
    useEffect(() => {
        if (isOpen) {
            queueMicrotask(() => {
                setQuery('');
                setSelectedIndex(0);
                inputRef.current?.focus();
            });
        }
    }, [isOpen]);

    const results = useMemo(() => searchAdmin(query), [query]);

    useEffect(() => {
        if (selectedIndex >= results.length) {
            queueMicrotask(() => setSelectedIndex(Math.max(0, results.length - 1)));
        }
    }, [results.length, selectedIndex]);

    const navigateToEntry = (entry: AdminSearchEntry) => {
        navigate(resolveAdminPath(entry.path, serverId));
        onClose();
    };

    const handleKeyDown = (e: React.KeyboardEvent) => {
        if (e.key === 'ArrowDown') {
            e.preventDefault();
            setSelectedIndex(prev => Math.min(results.length - 1, prev + 1));
        } else if (e.key === 'ArrowUp') {
            e.preventDefault();
            setSelectedIndex(prev => Math.max(0, prev - 1));
        } else if (e.key === 'Enter') {
            e.preventDefault();
            const target = results[selectedIndex];
            if (target) navigateToEntry(target);
        }
    };

    if (!isOpen) return null;

    return (
        <div
            className="vora-scrim fixed inset-0 z-[300] flex items-start justify-center pt-[15vh] backdrop-blur-sm p-4"
            onClick={onClose}
        >
            <div
                ref={cardRef}
                role="dialog"
                aria-modal="true"
                aria-label="Find a page or a setting"
                className="vora-panel rounded-[var(--vora-shape-dialog)] bg-[var(--vora-bg-surface)] shadow-[var(--vora-shadow-overlay)] w-full max-w-xl overflow-hidden"
                onClick={e => e.stopPropagation()}
            >
                <div className="relative border-b border-[var(--vora-border-subtle)]">
                    <svg className="w-4 h-4 absolute left-4 top-1/2 -translate-y-1/2 text-[var(--vora-text-muted)] pointer-events-none" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                        <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M21 21l-4.35-4.35m0 0A7.5 7.5 0 1010.5 18a7.46 7.46 0 006.15-3.35z" />
                    </svg>
                    <input
                        ref={inputRef}
                        type="text"
                        value={query}
                        onChange={e => { setQuery(e.target.value); setSelectedIndex(0); }}
                        onKeyDown={handleKeyDown}
                        placeholder="Find a page or a setting…"
                        className="w-full bg-transparent border-none pl-11 pr-4 py-4 text-base text-[var(--vora-text-primary)] placeholder:text-[var(--vora-text-muted)] focus:outline-none"
                    />
                </div>

                <div className="max-h-[50vh] overflow-y-auto py-2">
                    {results.length === 0 ? (
                        <div className="px-4 py-8 text-center text-sm text-[var(--vora-text-muted)]">
                            Nothing matches.
                        </div>
                    ) : (
                        results.map((entry, index) => {
                            const isSelected = index === selectedIndex;
                            return (
                                <button
                                    key={`${entry.place}:${entry.label}`}
                                    type="button"
                                    onClick={() => navigateToEntry(entry)}
                                    onMouseEnter={() => setSelectedIndex(index)}
                                    className={`vora-focus-fill w-full text-left px-4 py-2.5 flex items-center gap-3 transition-colors ${isSelected ? 'bg-[var(--vora-accent-soft)] text-[var(--vora-accent-text)]' : 'text-[var(--vora-text-primary)]'}`}
                                >
                                    <svg className="w-4 h-4 shrink-0 opacity-70" fill="none" stroke="currentColor" viewBox="0 0 24 24">{Icons[entry.icon]}</svg>
                                    <span className="text-sm font-semibold truncate flex-1">{entry.label}</span>
                                    <span className={`text-[10px] font-bold uppercase tracking-widest shrink-0 ${isSelected ? 'text-[var(--vora-accent-active)]' : 'text-[var(--vora-text-muted)]'}`}>
                                        {entry.place}
                                    </span>
                                </button>
                            );
                        })
                    )}
                </div>

                <div className="border-t border-[var(--vora-border-subtle)] px-4 py-2 flex items-center justify-between text-[11px] text-[var(--vora-text-muted)]">
                    <div className="flex items-center gap-3">
                        <span><kbd className="font-mono px-1.5 py-0.5 rounded border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)]">↑↓</kbd> navigate</span>
                        <span><kbd className="font-mono px-1.5 py-0.5 rounded border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)]">↵</kbd> open</span>
                        <span><kbd className="font-mono px-1.5 py-0.5 rounded border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)]">esc</kbd> close</span>
                    </div>
                    <span>{results.length} result{results.length === 1 ? '' : 's'}</span>
                </div>
            </div>
        </div>
    );
}
