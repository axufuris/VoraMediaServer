import { describe, it, expect } from 'vitest';
import { fixMatchFailedFor, type AdminAlertEvent } from './adminNotificationService';

const alert = (contextJson?: string | null): AdminAlertEvent => ({
    severity: 'Warning', title: 'Fix match of "Dark" failed', message: 'Nothing changed.', contextJson, timestamp: '2026-12-29T10:00:00Z',
});

describe('the title a failed Fix match notice is about', () => {
    it('reads the title id the server put in the notice', () => {
        expect(fixMatchFailedFor(alert('{"fixMatchFailed":"6F0D3C55-0000-4000-8000-000000000001"}'))).toBe('6f0d3c55-0000-4000-8000-000000000001');
    });

    it('finds none in a notice about something else, without context, or with context it cannot read', () => {
        expect(fixMatchFailedFor(alert('{"foo":1}'))).toBeNull();
        expect(fixMatchFailedFor(alert(null))).toBeNull();
        expect(fixMatchFailedFor(alert(undefined))).toBeNull();
        expect(fixMatchFailedFor(alert('not json'))).toBeNull();
        expect(fixMatchFailedFor(alert('null'))).toBeNull();
    });
});
