import { describe, it, expect } from 'vitest';
import { renderHook, waitFor } from '@testing-library/react';
import { useCardsInSteps } from './useCardsInSteps';

describe('useCardsInSteps', () => {
    it('starts with the first screens and works up to every card', async () => {
        const seen: number[] = [];
        const { result } = renderHook(() => {
            const count = useCardsInSteps(700, 80);
            seen.push(count);
            return count;
        });
        await waitFor(() => expect(result.current).toBe(700));
        expect(seen[0]).toBe(80);
        expect(seen).toContain(280);
    });

    it('shows a short list whole', () => {
        const { result } = renderHook(() => useCardsInSteps(12, 80));
        expect(result.current).toBe(12);
    });

    it('takes no cards away when the list is loaded again, and follows it when it shrinks or grows', async () => {
        const { result, rerender } = renderHook(({ total }) => useCardsInSteps(total, 80), { initialProps: { total: 500 } });
        await waitFor(() => expect(result.current).toBe(500));
        rerender({ total: 0 });
        expect(result.current).toBe(0);
        rerender({ total: 480 });
        expect(result.current).toBe(480);
        rerender({ total: 1500 });
        await waitFor(() => expect(result.current).toBe(1500));
    });
});
