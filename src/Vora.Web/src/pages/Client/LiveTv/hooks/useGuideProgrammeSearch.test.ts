import { describe, expect, it } from 'vitest';
import { guideSearchTerm, programmeChannelIds } from './useGuideProgrammeSearch';
import type { TaggedLiveTvSearchResult } from '../../../../api/Discovery/searchService';
import type { IptvChannelVM } from '../../../../api/Iptv/iptvAdminService';

const hit = (externalChannelId: string): TaggedLiveTvSearchResult => ({
    channel: { id: externalChannelId, externalChannelId, name: externalChannelId } as IptvChannelVM,
    program: null,
    isLive: false,
    match: 'Program',
    recordingScheduled: false,
    serverId: 's1',
    serverName: 'Home',
});

describe('guideSearchTerm', () => {
    it('asks the server only from three characters, trimmed', () => {
        expect(guideSearchTerm('')).toBeNull();
        expect(guideSearchTerm('  ab  ')).toBeNull();
        expect(guideSearchTerm('  arsenal ')).toBe('arsenal');
    });
});

describe('programmeChannelIds', () => {
    it('keys channels by their guide id in lower case', () => {
        expect([...programmeChannelIds([hit('Sky.Sports1'), hit('sky.sports1'), hit('bbc.one')])]).toEqual(['sky.sports1', 'bbc.one']);
    });
});
