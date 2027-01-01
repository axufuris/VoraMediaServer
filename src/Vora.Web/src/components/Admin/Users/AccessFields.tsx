import { useState, type ReactNode } from 'react';
import Radio from '../Primitives/Radio';
import type { AccessGrant, OfflineQuality } from '../../../api/Users/accessTemplateService';
import type { IptvPlaylistVM } from '../../../api/Iptv/iptvAdminService';
import type { LibrarySummary } from '../../../api/Media/libraryService';
import ProviderAccessList from '../../Common/ProviderAccessList';
import type { AccountRequestApproval, RequestApprovalMode } from '../../../api/Discovery/requestApprovalService';
import { ACCOUNT_APPROVAL_ORDER, ACCOUNT_APPROVAL_TEXT } from '../Requests/approvalText';
import InfoTip from '../Primitives/InfoTip';
import { SelectField, TextField } from '../../Client/Primitives/Field';
import Checkbox from '../Primitives/Checkbox';
import CheckboxRow from '../Primitives/CheckboxRow';
import { TabStrip } from '../../Client/Primitives/Tabs';

type AccessTab = 'libraries' | 'liveTv' | 'podcasts' | 'discover' | 'requests';

const TABS: { id: AccessTab; label: string }[] = [
    { id: 'libraries', label: 'Libraries' },
    { id: 'liveTv', label: 'Live TV' },
    { id: 'podcasts', label: 'Podcasts' },
    { id: 'discover', label: 'Discover' },
    { id: 'requests', label: 'Requests & AI' },
];

const GB = 1024 ** 3;

interface AccessFieldsProps {
    value: AccessGrant;
    onChange: (value: AccessGrant) => void;
    libraries: LibrarySummary[];
    iptvPlaylists: IptvPlaylistVM[];
    isAdmin?: boolean;
    requestRules?: ReactNode;
    // The server's approval mode, when known: Disabled stops this account's requests too.
    serverApprovalMode?: RequestApprovalMode;
}

const APPROVAL_HINTS: Record<AccountRequestApproval, string> = {
    ServerDefault: 'Follows the approval mode set under Requests → Approval Rules.',
    Conditional: 'Requests that pass the approval rules are sent at once; the rest wait for you.',
    Manual: 'Every request from this account waits for you.',
    Automatic: 'Every request from this account is sent at once.',
};

const toggled = (list: string[], id: string) => list.includes(id) ? list.filter(x => x !== id) : [...list, id];

// What an account can reach, edited in five tabs. The same fields edit one account
// (UserAccessModal) and a template (AccessTemplateModal). An admin always has every
// library and channel list, timeshift, recording, their own podcast feeds, Discover,
// the release calendar and subtitle downloads.
export default function AccessFields({ value, onChange, libraries, iptvPlaylists, isAdmin = false, requestRules, serverApprovalMode }: AccessFieldsProps) {
    const [activeTab, setActiveTab] = useState<AccessTab>('libraries');
    const [quotaGb, setQuotaGb] = useState(() => value.dvrStorageQuotaBytes / GB || 0);
    const set = (change: Partial<AccessGrant>) => onChange({ ...value, ...change });

    return (
        <div>
            <TabStrip tabs={TABS.map(tab => ({ key: tab.id, label: tab.label }))} active={activeTab} onChange={setActiveTab} className="mb-6" />

            <div className="min-h-[280px]">
                {activeTab === 'libraries' && (
                    <>
                        <p className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-3">Libraries they can see</p>
                        <div className="flex gap-6 mb-4">
                            <label className={`flex items-center gap-2 ${isAdmin ? 'opacity-50 cursor-not-allowed' : 'cursor-pointer'}`}>
                                <Radio checked={isAdmin || value.hasAllLibraryAccess} onChange={() => set({ hasAllLibraryAccess: true })} disabled={isAdmin} />
                                <span className="text-sm text-[var(--vora-text-primary)]">All Libraries</span>
                            </label>
                            <label className={`flex items-center gap-2 ${isAdmin ? 'opacity-50 cursor-not-allowed' : 'cursor-pointer'}`}>
                                <Radio checked={!isAdmin && !value.hasAllLibraryAccess} onChange={() => set({ hasAllLibraryAccess: false })} disabled={isAdmin} />
                                <span className="text-sm text-[var(--vora-text-primary)]">Selected Libraries</span>
                            </label>
                        </div>

                        {!isAdmin && !value.hasAllLibraryAccess && (
                            <div className="bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded-md p-3 space-y-2.5">
                                {libraries.length === 0 && <p className="text-sm text-[var(--vora-text-muted)]">No libraries yet.</p>}
                                {libraries.map(lib => (
                                    <label key={lib.id} className="flex items-center gap-3 cursor-pointer select-none">
                                        <Checkbox checked={value.allowedLibraryIds.includes(lib.id)} onChange={() => set({ allowedLibraryIds: toggled(value.allowedLibraryIds, lib.id) })} />
                                        <span className="text-sm font-medium text-[var(--vora-text-primary)]">{lib.name}</span>
                                    </label>
                                ))}
                            </div>
                        )}

                        <div className="mt-5 space-y-4 pt-5 border-t border-[var(--vora-border-subtle)]">
                            <CheckboxRow
                                checked={isAdmin || value.canSearchSubtitles}
                                onChange={v => set({ canSearchSubtitles: v })}
                                label="Allow subtitle downloads"
                                hint="Find Subtitles in the player searches the server's subtitle provider and adds the file they pick to the title, for everyone. When off, every app hides Find Subtitles for this account."
                                disabled={isAdmin}
                            />
                            <CheckboxRow
                                checked={isAdmin || value.canDownloadBookFiles}
                                onChange={v => set({ canDownloadBookFiles: v })}
                                label="Allow book downloads"
                                hint="Reading apps such as KOReader can download this account's e-book and comic files. Files stay on the device, outside Vora's control. Reading in Vora's own apps works either way."
                                disabled={isAdmin}
                            />
                        </div>
                        <div className="mt-4">
                            <CheckboxRow
                                checked={isAdmin || value.canSaveOffline}
                                onChange={v => set({ canSaveOffline: v })}
                                label="Allow downloads for offline use"
                                hint="Save books, music, films and shows in Vora's phone, tablet and Windows apps to use them without a connection. They stay inside the app, and it removes them when this is turned off."
                                disabled={isAdmin}
                            />
                            {(isAdmin || value.canSaveOffline) && (
                                <div className="mt-3 pl-7">
                                    <label htmlFor="access-offline-quality" className="block text-sm font-medium text-[var(--vora-text-primary)] mb-1.5">Best video quality they can save</label>
                                    <SelectField
                                        id="access-offline-quality"
                                        value={isAdmin ? 'Original' : value.bestOfflineQuality}
                                        onChange={e => set({ bestOfflineQuality: e.target.value as OfflineQuality })}
                                        disabled={isAdmin}
                                        className="max-w-xs"
                                    >
                                        <option value="Original">Original</option>
                                        <option value="P1080">1080p</option>
                                        <option value="P720">720p</option>
                                    </SelectField>
                                </div>
                            )}
                        </div>
                        <div className="mt-4">
                            <CheckboxRow
                                checked={isAdmin || value.canUseReadAlong}
                                onChange={v => set({ canUseReadAlong: v })}
                                label="Allow read-along"
                                hint="Follow the words of an e-book while its audiobook plays. When off, every app hides Read-along for this account."
                                disabled={isAdmin}
                            />
                        </div>
                    </>
                )}

                {activeTab === 'liveTv' && (
                    <>
                        <p className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-3">Live TV & Radio providers they can see</p>
                        <div className="flex gap-6 mb-4">
                            <label className={`flex items-center gap-2 ${isAdmin ? 'opacity-50 cursor-not-allowed' : 'cursor-pointer'}`}>
                                <Radio checked={isAdmin || value.hasAllIptvAccess} onChange={() => set({ hasAllIptvAccess: true })} disabled={isAdmin} />
                                <span className="text-sm text-[var(--vora-text-primary)]">All Providers</span>
                            </label>
                            <label className={`flex items-center gap-2 ${isAdmin ? 'opacity-50 cursor-not-allowed' : 'cursor-pointer'}`}>
                                <Radio checked={!isAdmin && !value.hasAllIptvAccess} onChange={() => set({ hasAllIptvAccess: false })} disabled={isAdmin} />
                                <span className="text-sm text-[var(--vora-text-primary)]">Selected Providers</span>
                            </label>
                        </div>

                        {!isAdmin && !value.hasAllIptvAccess && (
                            <div className="bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded-md p-3 mb-4">
                                <ProviderAccessList
                                    providers={iptvPlaylists}
                                    selectedIds={value.allowedIptvPlaylistIds}
                                    onToggle={id => set({ allowedIptvPlaylistIds: toggled(value.allowedIptvPlaylistIds, id) })}
                                />
                            </div>
                        )}

                        <div className="pt-5 border-t border-[var(--vora-border-subtle)]">
                            <CheckboxRow
                                checked={isAdmin || value.canTimeshiftIptv}
                                onChange={v => set({ canTimeshiftIptv: v })}
                                label={`Allow timeshift on IPTV streams${isAdmin ? ' (admins always have this)' : ''}`}
                                hint="When on, streams are buffered server-side so they can pause and seek backwards. When off, the channel plays live with no rewind — the server proxies the stream but doesn't transcode or buffer, which uses far less CPU and disk per active viewer."
                                disabled={isAdmin}
                            />
                        </div>

                        <div className="mt-5 pt-5 border-t border-[var(--vora-border-subtle)]">
                            <p className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-3">DVR</p>
                            <div className="space-y-4">
                                <CheckboxRow
                                    checked={isAdmin || value.canRecordLiveTv}
                                    onChange={v => set({ canRecordLiveTv: v })}
                                    label="Allow recording Live TV"
                                    info="Lets this account record programs from Live TV to the server's disk. Its main profile can still turn recording off for its other profiles."
                                    disabled={isAdmin}
                                />
                                <div className="ml-7 flex items-center gap-4">
                                    <div className="flex shrink-0 items-center gap-1.5">
                                        <label htmlFor="access-dvr-quota" className="flex flex-col">
                                            <span className="text-sm font-semibold text-[var(--vora-text-primary)]">Storage quota (GB)</span>
                                            <span className="text-xs text-[var(--vora-text-muted)]">0 = unlimited</span>
                                        </label>
                                        <InfoTip label="Storage quota">How much disk space this account's recordings may use together. Once it is full, new recordings fail until some are deleted.</InfoTip>
                                    </div>
                                    <TextField
                                        id="access-dvr-quota"
                                        type="number"
                                        min={0}
                                        value={quotaGb}
                                        onChange={e => {
                                            const gb = Math.max(0, parseFloat(e.target.value) || 0);
                                            setQuotaGb(gb);
                                            set({ dvrStorageQuotaBytes: Math.round(gb * GB) });
                                        }}
                                        className="w-24 text-center font-semibold"
                                    />
                                </div>
                            </div>
                        </div>
                    </>
                )}

                {activeTab === 'podcasts' && (
                    <CheckboxRow
                        checked={isAdmin || value.canAddCustomPodcastFeeds}
                        onChange={v => set({ canAddCustomPodcastFeeds: v })}
                        label="Allow adding their own podcast feeds"
                        hint="When on, they can paste any RSS URL and use iTunes search to subscribe to podcasts. When off, they can only subscribe to shows in the server's list, under Podcasts. An account's main profile can also restrict its other profiles from Account Settings."
                        disabled={isAdmin}
                    />
                )}

                {activeTab === 'discover' && (
                    <div className="space-y-4">
                        <CheckboxRow
                            checked={isAdmin || value.canUseDiscover}
                            onChange={v => set({ canUseDiscover: v })}
                            label="Show Discover"
                            hint="Trending, popular and upcoming titles from the discovery providers, including ones that aren't on this server. When off, every app hides Discover for this account."
                            disabled={isAdmin}
                        />
                        <CheckboxRow
                            checked={isAdmin || value.canUseReleaseCalendar}
                            onChange={v => set({ canUseReleaseCalendar: v })}
                            label="Show the release calendar"
                            hint="Upcoming movie and episode release dates. When off, every app hides the calendar for this account."
                            disabled={isAdmin}
                        />
                    </div>
                )}

                {activeTab === 'requests' && (
                    <>
                        <p className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-3">Request permissions</p>
                        <div className="space-y-4 mb-6">
                            <CheckboxRow
                                checked={value.canRequestMedia}
                                onChange={v => set({ canRequestMedia: v })}
                                label="Allow requesting media"
                                info="Lets this account ask for movies and shows that aren't on the server. Whether a request is sent right away or waits for you is set below."
                            />
                            <div className={!value.canRequestMedia ? 'opacity-50' : ''}>
                                <label htmlFor="access-request-approval" className="block text-sm font-medium text-[var(--vora-text-primary)] mb-1.5">Approving their requests</label>
                                <SelectField
                                    id="access-request-approval"
                                    value={value.requestApproval}
                                    onChange={e => set({ requestApproval: e.target.value as AccountRequestApproval })}
                                    disabled={!value.canRequestMedia}
                                    className="max-w-xs"
                                >
                                    {ACCOUNT_APPROVAL_ORDER.map(option => (
                                        <option key={option} value={option}>{ACCOUNT_APPROVAL_TEXT[option]}</option>
                                    ))}
                                </SelectField>
                                <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">{APPROVAL_HINTS[value.requestApproval]}</p>
                                {serverApprovalMode === 'Disabled' && (
                                    <p role="note" className="text-xs text-[var(--vora-text-secondary)] mt-1.5">
                                        Requests are off for the whole server (Requests → Approval Rules), so this account sends none until they are turned back on.
                                    </p>
                                )}
                            </div>
                            {value.canRequestMedia && requestRules}
                        </div>

                        <div className="pt-5 border-t border-[var(--vora-border-subtle)]">
                            <p className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-3">AI Features</p>
                            <CheckboxRow
                                checked={value.enableAiRecommendations}
                                onChange={v => set({ enableAiRecommendations: v })}
                                label="Enable AI recommendations"
                                info="Adds rows of AI suggestions to this account's For You page. It needs the AI connection set up, and what the account has watched is sent to the AI service to make them."
                            />
                        </div>
                    </>
                )}
            </div>
        </div>
    );
}
