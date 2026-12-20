import { describe, expect, it } from 'vitest';
import type { LiveTvSearchResult } from '../api/Discovery/searchService';
import { channelLine, listedReminderIds, liveTvResultKey, liveTvSubtitle, liveTvTitle, liveTvWhen, searchReminderId } from './liveTvSearchLabels';

const now = new Date(2026, 11, 19, 15, 0, 0);
const iso = (d: Date) => d.toISOString();

const result = (start: Date, overrides: Partial<LiveTvSearchResult> = {}): LiveTvSearchResult => ({
    channel: { id: 'ch1', playlistId: 'p1', playlistName: 'Sky', externalChannelId: 'sky', channelNumber: '401', name: 'Sky Sports', streamUrl: 'vora-channel:ch1', kind: 'Tv', isHiddenByAdmin: false } as LiveTvSearchResult['channel'],
    program: { id: 'p', channelId: 'sky', title: 'Live Premier League', startTime: iso(start), endTime: iso(new Date(start.getTime() + 7_200_000)), contentRating: 'NR' },
    isLive: false,
    match: 'Program',
    recordingScheduled: false,
    ...overrides,
});

const time = (d: Date) => d.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });

describe('Live TV search labels', () => {
    it('says Live now for what is on', () => {
        expect(liveTvWhen(result(now, { isLive: true }), now)).toBe('Live now');
    });

    it('names today and tomorrow, and the day further out', () => {
        const today = new Date(2026, 11, 19, 17, 30);
        const tomorrow = new Date(2026, 11, 20, 9, 0);
        const later = new Date(2026, 11, 22, 20, 0);

        expect(liveTvWhen(result(today), now)).toBe(`Today ${time(today)}`);
        expect(liveTvWhen(result(tomorrow), now)).toBe(`Tomorrow ${time(tomorrow)}`);
        expect(liveTvWhen(result(later), now)).toBe(`${later.toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' })}, ${time(later)}`);
    });

    it('titles a programme by itself and a channel match by the channel, with what is on now beside it', () => {
        const programHit = result(new Date(2026, 11, 19, 17, 30));
        const channelHit = result(now, { match: 'Channel', isLive: true });

        expect(liveTvTitle(programHit)).toBe('Live Premier League');
        expect(liveTvSubtitle(programHit, now)).toBe(`Today ${time(new Date(2026, 11, 19, 17, 30))} • 401 Sky Sports`);
        expect(liveTvTitle(channelHit)).toBe('Sky Sports');
        expect(liveTvSubtitle(channelHit, now)).toBe('Live now • Live Premier League • Channel 401');
        expect(liveTvSubtitle({ ...channelHit, channel: { ...channelHit.channel, channelNumber: undefined } }, now)).toBe('Live now • Live Premier League');
    });

    it('puts the number before the channel name when there is one', () => {
        expect(channelLine({ name: 'BBC One', channelNumber: '101' })).toBe('101 BBC One');
        expect(channelLine({ name: 'Pluto Movies', channelNumber: undefined })).toBe('Pluto Movies');
    });

    it('keys a result by server, channel and programme', () => {
        expect(liveTvResultKey({ ...result(now), serverId: 's1', serverName: 'Home' })).toBe('s1-ch1-p');
        expect(liveTvResultKey({ ...result(now), program: null, serverId: 's1', serverName: 'Home' })).toBe('s1-ch1-now');
    });

    it('takes the listed reminders over the result once another device changes them', () => {
        const hit = { ...result(now), reminderId: 'r-old', serverId: 's1', serverName: 'Home' };
        const listed = { s1: listedReminderIds('s1', [{ id: 'r-new', programId: 'p', channel: hit.channel }]) };
        expect(searchReminderId(hit, {}, {})).toBe('r-old');
        expect(searchReminderId(hit, {}, listed)).toBe('r-new');
        expect(searchReminderId(hit, {}, { s1: {} })).toBeNull();
        expect(searchReminderId(hit, {}, { s2: {} })).toBe('r-old');
        expect(searchReminderId(hit, { 's1-ch1-p': null }, listed)).toBeNull();
    });
});
