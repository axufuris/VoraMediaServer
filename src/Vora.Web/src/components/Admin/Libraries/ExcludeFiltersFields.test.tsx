import { useState } from 'react';
import { expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { DialogProvider } from '../../../dialogs';
import ExcludeFiltersFields from './ExcludeFiltersFields';

const show = (first: string[]) => {
    const changed = vi.fn();
    const Page = () => {
        const [filters, setFilters] = useState(first);
        return <ExcludeFiltersFields filters={filters} onChange={next => { changed(next); setFilters(next); }} />;
    };
    render(<DialogProvider><Page /></DialogProvider>);
    return changed;
};

it('keeps folders with a comma in their name apart from the words', () => {
    const changed = show(['.part', '/media/books/Old, and odd']);
    const words = screen.getByRole('textbox', { name: 'Exclude filters' });

    expect(words).toHaveValue('.part');
    fireEvent.change(words, { target: { value: '.part, ' } });
    expect(words).toHaveValue('.part, ');
    fireEvent.change(words, { target: { value: '.part, WIP' } });
    expect(changed).toHaveBeenLastCalledWith(['.part', 'WIP', '/media/books/Old, and odd']);
});

it('adds and removes a folder', () => {
    const changed = show([]);

    fireEvent.change(screen.getByPlaceholderText('Pick or paste a folder to skip'), { target: { value: ' /media/books/old ' } });
    fireEvent.click(screen.getByRole('button', { name: 'Leave out' }));
    expect(changed).toHaveBeenLastCalledWith(['/media/books/old']);

    fireEvent.click(screen.getByRole('button', { name: 'Scan /media/books/old again' }));
    expect(changed).toHaveBeenLastCalledWith([]);
});
