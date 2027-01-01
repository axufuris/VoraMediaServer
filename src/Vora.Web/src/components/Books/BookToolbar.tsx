import { useState } from 'react';
import Chip from '../Client/Primitives/Chip';
import { TextField } from '../Client/Primitives/Field';
import MenuItem from '../Client/Primitives/MenuItem';
import { statusesFor, type LibraryView } from './bookView';

interface BookToolbarProps<S extends string> {
    sorts: readonly { value: S; label: string }[];
    startsDescending: (sort: S) => boolean;
    noun: string;
    nouns?: string;
    view: LibraryView<S>;
    onChange: (view: LibraryView<S>) => void;
    search: string;
    onSearch: (search: string) => void;
    count: number;
    isAdmin?: boolean;
    onSelect?: () => void;
}

export default function BookToolbar<S extends string>({ sorts, startsDescending, noun, nouns = `${noun}s`, view, onChange, search, onSearch, count, isAdmin = false, onSelect }: BookToolbarProps<S>) {
    return (
        <div className="mb-6 flex flex-wrap items-center gap-2">
            <ChoiceMenu label="Show" options={statusesFor(isAdmin)} value={view.status} onChoose={status => onChange({ ...view, status })} />
            <ChoiceMenu label="Sort" options={sorts} value={view.sort} onChoose={sort => onChange({ ...view, sort, descending: startsDescending(sort) })} />
            <Chip
                size="lg"
                type="button"
                onClick={() => onChange({ ...view, descending: !view.descending })}
                aria-label={view.descending ? 'Sorted descending. Switch to ascending' : 'Sorted ascending. Switch to descending'}
                title={view.descending ? 'Descending' : 'Ascending'}
            >
                <svg aria-hidden="true" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                    <path d={view.descending ? 'M12 5v14M19 12l-7 7-7-7' : 'M12 19V5M5 12l7-7 7 7'} />
                </svg>
            </Chip>
            <TextField
                type="search"
                fieldSize="sm"
                aria-label="Search this library"
                placeholder={`Search ${nouns}`}
                value={search}
                onChange={event => onSearch(event.target.value)}
                className="w-56 max-md:w-full"
            />
            {onSelect && count > 0 && <Chip size="lg" type="button" onClick={onSelect}>Select</Chip>}
            <span className="ml-auto text-sm" style={{ color: 'var(--vora-text-muted)' }} role="status">
                {count.toLocaleString()} {count === 1 ? noun : nouns}
            </span>
        </div>
    );
}

interface ChoiceMenuProps<T extends string> {
    label: string;
    options: readonly { value: T; label: string }[];
    value: T;
    onChoose: (value: T) => void;
}

function ChoiceMenu<T extends string>({ label, options, value, onChoose }: ChoiceMenuProps<T>) {
    const [open, setOpen] = useState(false);
    const current = options.find(option => option.value === value);
    return (
        <div className="relative inline-block">
            <Chip size="lg" type="button" aria-haspopup="menu" aria-expanded={open} onClick={() => setOpen(shown => !shown)}>
                {label}: {current?.label}
                <svg aria-hidden="true" width="10" height="10" viewBox="0 0 24 24" fill="currentColor"><path d="M7 10l5 5 5-5z" /></svg>
            </Chip>
            {open && (
                <>
                    <div className="fixed inset-0 z-[150]" onClick={() => setOpen(false)} />
                    <div className="vora-panel absolute left-0 z-[200] mt-2 w-52 overflow-hidden rounded-xl">
                        <div className="py-1" role="menu" aria-label={label}>
                            {options.map(option => {
                                const active = option.value === value;
                                return (
                                    <MenuItem
                                        key={option.value}
                                        type="button"
                                        role="menuitemradio"
                                        aria-checked={active}
                                        tone={active ? 'accent' : 'default'}
                                        className="justify-between"
                                        onClick={() => { onChoose(option.value); setOpen(false); }}
                                    >
                                        <span>{option.label}</span>
                                        {active && (
                                            <svg aria-hidden="true" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3" strokeLinecap="round" strokeLinejoin="round"><polyline points="20 6 9 17 4 12" /></svg>
                                        )}
                                    </MenuItem>
                                );
                            })}
                        </div>
                    </div>
                </>
            )}
        </div>
    );
}
