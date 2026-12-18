import { useCallback, useEffect, useState } from 'react';
import { Link, Navigate, useNavigate, useParams } from 'react-router-dom';
import { userIdForServer } from '../../api/client';
import { iptvAdminService, type IptvPlaylistVM } from '../../api/Iptv/iptvAdminService';
import { libraryService, type LibrarySummary } from '../../api/Media/libraryService';
import type { UserProfileVM } from '../../api/Users/profileService';
import { userService, type UserVM } from '../../api/Users/userService';
import FeatureTabs from '../../components/Admin/Features/FeatureTabs';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import { resolveAdminPath } from '../../components/Admin/Shell/adminNavData';
import UserAccessModal from '../../components/Admin/UserAccessModal';
import AccountPanel from '../../components/Admin/Users/AccountPanel';
import AccountsTable from '../../components/Admin/Users/AccountsTable';
import AddUserModal from '../../components/Admin/Users/AddUserModal';
import ClearViewingHistoryModal from '../../components/Admin/Users/ClearViewingHistoryModal';
import InvitationsPanel from '../../components/Admin/Users/InvitationsPanel';
import ShowtimesLocationModal from '../../components/Admin/Users/ShowtimesLocationModal';
import SignUpCard from '../../components/Admin/Users/SignUpCard';
import { useDialog } from '../../dialogs';
import { resolveReason } from '../../utils/apiError';

type UsersTabKey = 'accounts' | 'sign-up';

const TABS: { key: UsersTabKey; label: string }[] = [
    { key: 'accounts', label: 'Accounts' },
    { key: 'sign-up', label: 'Sign-up & invitations' },
];

const DEFAULT_TAB: UsersTabKey = 'accounts';

const usersTabPath = (tab: UsersTabKey, serverId?: string) => resolveAdminPath(`/admin/users/${tab}`, serverId);

const isTabKey = (value?: string): value is UsersTabKey => TABS.some(tab => tab.key === value);

function namesOf(users: UserVM[]): string {
    const names = users.map(u => u.displayName);
    return names.length <= 5 ? names.join(', ') : `${names.slice(0, 5).join(', ')} and ${names.length - 5} more`;
}

// Accounts in a table that stays usable with dozens of people (search, filters, sort,
// bulk actions), each opening in a side panel; and how new people sign up, with the
// email invitations still waiting, on a second tab. The tab is in the address
// (`/admin/users/:tab`); the old Email Invitations page redirects to the second tab.
export default function UserManagementPage() {
    const dialog = useDialog();
    const navigate = useNavigate();
    const { serverId, tab } = useParams<{ serverId?: string; tab?: string }>();
    const currentAccountId = userIdForServer(serverId);

    const [users, setUsers] = useState<UserVM[]>([]);
    const [libraries, setLibraries] = useState<LibrarySummary[]>([]);
    const [iptvPlaylists, setIptvPlaylists] = useState<IptvPlaylistVM[]>([]);
    const [loading, setLoading] = useState(true);
    const [busy, setBusy] = useState(false);
    const [invitationsKey, setInvitationsKey] = useState(0);

    const [openUserId, setOpenUserId] = useState<string | null>(null);
    const [addingUser, setAddingUser] = useState(false);
    const [editingAccess, setEditingAccess] = useState(false);
    const [editingShowtimes, setEditingShowtimes] = useState<UserProfileVM | null>(null);
    const [clearingHistory, setClearingHistory] = useState<UserProfileVM | null>(null);

    const loadData = useCallback(async () => {
        try {
            const [usersData, libsData, iptvData] = await Promise.all([
                userService.getAllUsers(serverId),
                libraryService.getLibraries(serverId),
                iptvAdminService.getPlaylists(serverId),
            ]);
            setUsers(usersData);
            setLibraries(libsData);
            setIptvPlaylists(iptvData);
        } catch (error) {
            console.error('Failed to load users', error);
        } finally {
            setLoading(false);
        }
    }, [serverId]);

    useEffect(() => {
        void loadData();
    }, [loadData]);

    const openUser = users.find(u => u.id === openUserId) ?? null;

    const runForEach = async (targets: UserVM[], action: (user: UserVM) => Promise<void>, failure: string) => {
        setBusy(true);
        const failed: string[] = [];
        try {
            for (const user of targets) {
                try {
                    await action(user);
                } catch (err) {
                    failed.push(`${user.displayName}: ${resolveReason(err) ?? 'unknown error'}`);
                }
            }
            await loadData();
        } finally {
            setBusy(false);
        }
        if (failed.length > 0) {
            await dialog.alert({ title: failure, message: failed.join('\n') });
        }
    };

    const turnOff = async (targets: UserVM[]) => {
        if (targets.length === 0) return;
        const confirmed = await dialog.confirm({
            title: targets.length === 1 ? `Turn off ${targets[0].displayName}?` : `Turn off ${targets.length} accounts?`,
            message: `${targets.length === 1 ? 'They' : namesOf(targets)} won't be able to sign in, and every device signed in is signed out. Profiles, history and settings are kept, and you can turn ${targets.length === 1 ? 'it' : 'them'} back on at any time.`,
            confirmText: 'Turn off',
            tone: 'danger',
        });
        if (!confirmed) return;
        await runForEach(targets, u => userService.disableUser(u.id, serverId), 'Some accounts were not turned off');
    };

    const turnOn = async (targets: UserVM[]) => {
        if (targets.length === 0) return;
        await runForEach(targets, u => userService.enableUser(u.id, serverId), 'Some accounts were not turned on');
    };

    const remove = async (targets: UserVM[]) => {
        if (targets.length === 0) return;
        const confirmed = await dialog.confirm({
            title: targets.length === 1 ? `Delete ${targets[0].displayName}?` : `Delete ${targets.length} accounts?`,
            message: `This removes ${targets.length === 1 ? 'the account' : namesOf(targets)} with every profile, watch history, rating, playlist and device. It can't be undone. To stop someone signing in but keep their things, turn the account off instead.`,
            confirmText: 'Delete',
            tone: 'danger',
        });
        if (!confirmed) return;
        if (openUserId && targets.some(u => u.id === openUserId)) setOpenUserId(null);
        await runForEach(targets, u => userService.deleteUser(u.id, serverId), 'Some accounts were not deleted');
    };

    const handleAccessSave = async (hasAllLibs: boolean, allowedLibs: string[], canRequest: boolean, autoApprove: boolean, enableAi: boolean, hasAllIptv: boolean, allowedIptv: string[], canRecordLiveTv: boolean, dvrQuotaBytes: number, canTimeshiftIptv: boolean, canAddCustomPodcastFeeds: boolean) => {
        if (!openUser) return;
        try {
            await userService.updateUserAccess(openUser.id, hasAllLibs, allowedLibs, canRequest, autoApprove, enableAi, hasAllIptv, allowedIptv, canRecordLiveTv, dvrQuotaBytes, canTimeshiftIptv, canAddCustomPodcastFeeds, serverId);
            setEditingAccess(false);
            await loadData();
        } catch {
            await dialog.alert('Failed to update user access.');
            throw new Error('Failed');
        }
    };

    if (!isTabKey(tab)) {
        return <Navigate to={usersTabPath(DEFAULT_TAB, serverId)} replace />;
    }

    const childModalOpen = editingAccess || editingShowtimes !== null || clearingHistory !== null;

    return (
        <div data-vora-page="">
            <PageHeader
                title="Users & Access"
                description="Who has an account, what each one can reach, and how new people sign up."
                actions={
                    <>
                        <Link to={resolveAdminPath('/admin/sign-in-providers', serverId)} className="vora-button-secondary">Sign-in providers</Link>
                        <button type="button" onClick={() => setAddingUser(true)} className="vora-button-primary">Add user</button>
                    </>
                }
            />

            <div className="px-8 max-md:px-4 pt-2 pb-10 max-w-6xl mx-auto">
                <FeatureTabs
                    tabs={TABS}
                    activeKey={tab}
                    onChange={key => { if (isTabKey(key)) navigate(usersTabPath(key, serverId)); }}
                />

                {tab === 'accounts' && (
                    loading ? (
                        <div className="vora-skeleton h-32" />
                    ) : (
                        <AccountsTable
                            users={users}
                            libraries={libraries}
                            hasLiveTv={iptvPlaylists.length > 0}
                            currentAccountId={currentAccountId}
                            busy={busy}
                            onOpen={user => setOpenUserId(user.id)}
                            onTurnOff={turnOff}
                            onTurnOn={turnOn}
                            onDelete={remove}
                        />
                    )
                )}

                {tab === 'sign-up' && (
                    <div className="space-y-8">
                        <SignUpCard serverId={serverId} onInvitationSent={() => setInvitationsKey(k => k + 1)} />
                        <InvitationsPanel serverId={serverId} refreshKey={invitationsKey} />
                    </div>
                )}
            </div>

            {openUser && (
                <AccountPanel
                    user={openUser}
                    libraries={libraries}
                    iptvPlaylists={iptvPlaylists}
                    serverId={serverId}
                    isSelf={openUser.id === currentAccountId}
                    busy={busy}
                    escapeCloses={!childModalOpen}
                    onClose={() => setOpenUserId(null)}
                    onEditAccess={() => setEditingAccess(true)}
                    onShowtimes={setEditingShowtimes}
                    onClearHistory={setClearingHistory}
                    onTurnOff={() => turnOff([openUser])}
                    onTurnOn={() => turnOn([openUser])}
                    onDelete={() => remove([openUser])}
                />
            )}

            {openUser && editingAccess && (
                <UserAccessModal
                    user={openUser}
                    libraries={libraries}
                    iptvPlaylists={iptvPlaylists}
                    onSave={handleAccessSave}
                    onClose={() => setEditingAccess(false)}
                />
            )}
            {editingShowtimes && (
                <ShowtimesLocationModal
                    profile={editingShowtimes}
                    serverId={serverId}
                    onClose={() => setEditingShowtimes(null)}
                    onSaved={async () => { setEditingShowtimes(null); await loadData(); }}
                />
            )}
            {clearingHistory && (
                <ClearViewingHistoryModal profile={clearingHistory} serverId={serverId} onClose={() => setClearingHistory(null)} />
            )}
            {addingUser && (
                <AddUserModal serverId={serverId} onClose={() => setAddingUser(false)} onCreated={() => { void loadData(); }} />
            )}
        </div>
    );
}
