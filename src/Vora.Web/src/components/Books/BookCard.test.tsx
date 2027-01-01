import { describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import type { BookListItem } from '../../api/Books/bookService';
import BookCard from './BookCard';

const book: BookListItem = { id: 'b1', libraryId: 'l1', format: 'EBook', title: 'Paper Boats', authors: 'Ada Salt', lengthSeconds: 0, editions: 1, positionSeconds: 0, progress: 0, isFinished: false, addedAt: '2026-12-01T00:00:00Z' };

const show = (shown: BookListItem) => render(<MemoryRouter><BookCard book={shown} onOpen={vi.fn()} onMenu={vi.fn()} onStart={vi.fn()} /></MemoryRouter>);

describe('BookCard', () => {
    it('offers to read a book', () => {
        show(book);
        expect(screen.getByRole('button', { name: 'Read Paper Boats' })).toBeInTheDocument();
    });

    it('does not offer to read a copy protected book', () => {
        show({ ...book, isProtected: true });
        expect(screen.queryByRole('button', { name: 'Read Paper Boats' })).not.toBeInTheDocument();
    });
});
