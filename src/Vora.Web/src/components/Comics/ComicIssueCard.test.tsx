import { describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import type { ComicIssueItem } from '../../api/Comics/comicService';
import ComicIssueCard from './ComicIssueCard';
import type { ComicActions } from './useComicActions';

const actions = { openIssue: vi.fn(), read: vi.fn() } as Partial<ComicActions> as ComicActions;

const show = (issue: Partial<ComicIssueItem>) => render(
    <MemoryRouter>
        <ComicIssueCard issue={{ id: 'i1', kind: 'Issue', title: 'Harbour Lights', seriesTitle: 'Harbour Lights', progress: 0, isFinished: false, ...issue } as ComicIssueItem} actions={actions} namesSeries onMenu={vi.fn()} />
    </MemoryRouter>,
);

describe('ComicIssueCard', () => {
    it('says the name of a comic with no number once', () => {
        show({});
        expect(screen.getAllByText('Harbour Lights')).toHaveLength(1);
    });

    it('says the number under the series', () => {
        show({ number: '3' });
        expect(screen.getByText('#3')).toBeInTheDocument();
    });
});
