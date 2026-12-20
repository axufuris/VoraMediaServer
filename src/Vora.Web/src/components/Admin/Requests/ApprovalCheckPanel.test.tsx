import { describe, it, expect, vi } from 'vitest';
import { fireEvent, render, screen, within } from '@testing-library/react';
import ApprovalCheckPanel from './ApprovalCheckPanel';
import type { DiscoveryItem } from '../../../api/Discovery/discoveryService';
import type { RequestDecision } from '../../../api/Discovery/requestApprovalService';

const api = vi.hoisted(() => ({
    search: vi.fn<() => Promise<DiscoveryItem[]>>(),
    check: vi.fn<() => Promise<RequestDecision>>(),
}));

vi.mock('../../../api/Discovery/discoveryService', () => ({ discoveryService: { search: () => api.search() } }));
vi.mock('../../../api/Discovery/requestApprovalService', () => ({ requestApprovalService: { check: () => api.check() } }));

const friendsDecision: RequestDecision = {
    requestStatus: 'Pending',
    autoApproved: false,
    reasons: ['EPISODE_LIMIT_EXCEEDED'],
    messages: ['228 missing episodes is more than the limit of 100.'],
    missingEpisodes: 228,
    missingSeasons: 10,
    mode: 'Conditional',
    checks: [
        { rule: 'Genres', found: 'Comedy', allowed: 'Needs approval: News, Soap, Talk', outcome: 'Passed' },
        { rule: 'Missing episodes', found: '228', allowed: 'At most 100', outcome: 'Failed' },
        { rule: 'Episodes in a season', found: '25 (season 3)', allowed: 'No limit', outcome: 'Off' },
    ],
};

describe('ApprovalCheckPanel', () => {
    it('shows every rule with what the title has, so the failing one stands out', async () => {
        api.search.mockResolvedValue([{ externalId: '1668', providerId: 'tmdb_discovery', title: 'Friends', type: 'TvShow', year: 1994 }]);
        api.check.mockResolvedValue(friendsDecision);
        render(<ApprovalCheckPanel hasUnsavedChanges={false} />);

        fireEvent.change(screen.getByLabelText('Title to try'), { target: { value: 'Friends' } });
        fireEvent.click(screen.getByRole('button', { name: 'Search' }));
        fireEvent.click(await screen.findByRole('button', { name: /Friends \(1994\)/ }));

        expect(await screen.findByText('Waits for approval')).toBeInTheDocument();
        expect(screen.getByText('What makes it wait')).toBeInTheDocument();
        expect(screen.getByText('228 missing episodes is more than the limit of 100.')).toBeInTheDocument();

        const rows = within(screen.getByRole('table')).getAllByRole('row').slice(1);
        expect(rows.map(r => within(r).getAllByRole('cell')[0].textContent)).toEqual(['Genres', 'Missing episodes', 'Episodes in a season']);
        expect(within(rows[1]).getByText('Fail')).toBeInTheDocument();
        expect(within(rows[1]).getAllByText('At most 100').length).toBeGreaterThan(0);
        expect(within(rows[0]).getByText('Pass')).toBeInTheDocument();
        expect(within(rows[2]).getByText('Off')).toBeInTheDocument();
    });
});
