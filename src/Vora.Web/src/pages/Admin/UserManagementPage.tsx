import { useCallback, useEffect, useState } from 'react';
import { Link, Navigate, useNavigate, useParams } from 'react-router-dom';
import { userIdForServer } from '../../api/client';
import { requestApprovalService, type RequestApprovalMode } from '../../api/Discovery/requestApprovalService';
import { iptvAdminService, type IptvPlaylistVM } from '../../api/Iptv/iptvAdminService';
import { libraryService, type LibrarySummary } from '../../api/Media/libraryService';
import { accessTemplateService, type AccessGrant, type AccessTemplateVM, type SaveAccessTemplateRequest } from '../../api/Users/accessTemplateService';
import type { UserProfileVM } from '../../api/Users/profileService';
import { userService, type UserVM } from '../../api/Users/userService';
import FeatureTabs from '../../components/Admin/Features/FeatureTabs';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import { resolveAdminPath } from '../../components/Admin/Shell/adminNavData';
import UserAccessModal from '../../components/Admin/UserAccessModal';
import AccessTemplateModal from '../../components/Admin/Users/AccessTemplateModal';
import AccessTemplatesPanel from '../../components/Admin/Users/AccessTemplatesPanel';
import { templateOf, templateRequest } from '../../components/Admin/Users/accessTemplates';
import type { AccountFilters } from '../../components/Admin/Users/accountFilters';
import AccountPanel from '../../components/Admin/Users/AccountPanel';
import AccountsTable from '../../components/Admin/Users/AccountsTable';
import AddUserModal from '../../components/Admin/Users/AddUserModal';
import ClearViewingHistoryModal from '../../components/Admin/Users/ClearViewingHistoryModal';
import InvitationsPanel from '../../components/Admin/Users/InvitationsPanel';
import ShowtimesLocationModal from '../../components/Admin/Users/ShowtimesLocationModal';
import SignUpCard from '../../components/Admin/Users/SignUpCard';
import { useDialog } from '../../dialogs';
import { resolveReason } from '../../utils/apiError';
import Button from '../../components/Client/Primitives/Button';
import { buttonClass } from '../../components/Client/Primitives/controlClasses';

type UsersTabKey = 'accounts' | 'templates' | 'sign-up';

const TABS: { key: UsersTabKey; label: string }[] = [
    { key: 'accounts', label: 'Accounts' },
    { key: 'templates', label: 'Access templates' },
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
// bulk actions), each opening in a side panel; access templates, named sets of access
// that new accounts start on and that accounts can be put on together; and how new
// people sign up, with the email invitations still waiting. The tab is in the address
// (`/admin/users/:tab`); the old Email Invitations page redirects to the sign-up tab.
export default function UserManagementPage() {
    const dialog = useDialog();
    const navigate = useNavigate();
    const { serverId, tab } = useParams<{ serverId?: string; tab?: string }>();
    const currentAccountId = userIdForServer(serverId);

    const [users, setUsers] = useState<UserVM[]>([]);
    const [libraries, setLibraries] = useState<LibrarySummary[]>([]);
    const [iptvPlaylists, setIptvPlaylists] = useState<IptvPlaylistVM[]>([]);
    const [templates, setTemplates] = useState<AccessTemplateVM[]>([]);
    const [approvalMode, setApprovalMode] = useState<RequestApprovalMode | null>(null);
    const [loading, setLoading] = useState(true);
    const [busy, setBusy] = useState(false);
    const [invitationsKey, setInvitationsKey] = useState(0);

    const [openUserId, setOpenUserId] = useState<string | null>(null);
    const [addingUser, setAddingUser] = useState(false);
    const [editingAccess, setEditingAccess] = useState(false);
    const [editingShowtimes, setEditingShowtimes] = useState<UserProfileVM | null>(null);
    const [clearingHistory, setClearingHistory] = useState<UserProfileVM | null>(null);
    const [editingTemplate, setEditingTemplate] = useState<AccessTemplateVM | 'new' | null>(null);
    const [accountFilters, setAccountFilters] = useState<{ key: number; filters: Partial<AccountFilters> }>({ key: 0, filters: {} });

    const loadData = useCallback(async () => {
        try {
            const [usersData, libsData, iptvData, templatesData] = await Promise.all([
                userService.getAllUsers(serverId),
                libraryService.getLibraries(serverId),
                iptvAdminService.getPlaylists(serverId),
                accessTemplateService.list(serverId),
            ]);
            setUsers(usersData);
            setLibraries(libsData);
            setIptvPlaylists(iptvData);
            setTemplates(templatesData);
        } catch (error) {
            console.error('Failed to load users', error);
        } finally {
            setLoading(false);
        }
    }, [serverId]);

    useEffect(() => {
        void loadData();
    }, [loadData]);

    useEffect(() => {
        let cancelled = false;
        requestApprovalService.getSettings(serverId)
            .then(settings => { if (!cancelled) setApprovalMode(settings.mode); })
            .catch(() => { });
        return () => { cancelled = true; };
    }, [serverId]);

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

    const applyTemplate = async (template: AccessTemplateVM, targets: UserVM[]) => {
        const accounts = targets.filter(u => !u.isAdmin);
        if (accounts.length === 0) return;
        const confirmed = await dialog.confirm({
            title: accounts.length === 1 ? `Put ${accounts[0].displayName} on ${template.name}?` : `Put ${accounts.length} accounts on ${template.name}?`,
            message: accounts.length === 1
                ? 'Their libraries, channel lists and features become the template\'s, and later changes to the template reach them too. Signed-in devices pick up the change straight away.'
                : `The libraries, channel lists and features of ${namesOf(accounts)} become the template's, and later changes to the template reach them too. Signed-in devices pick up the change straight away.`,
            confirmText: 'Apply template',
        });
        if (!confirmed) return;
        setBusy(true);
        try {
            const result = await accessTemplateService.apply(template.id, accounts.map(u => u.id), serverId);
            await loadData();
            if (result.notFound > 0) {
                await dialog.alert({ title: 'Template applied', message: `${result.applied} ${result.applied === 1 ? 'account is' : 'accounts are'} on ${template.name}. ${result.notFound} no longer existed.` });
            }
        } catch (err) {
            await dialog.alert({ title: 'Template not applied', message: resolveReason(err) ?? 'Could not apply the template.' });
        } finally {
            setBusy(false);
        }
    };

    const saveTemplate = async (request: SaveAccessTemplateRequest) => {
        if (editingTemplate === 'new') await accessTemplateService.create(request, serverId);
        else if (editingTemplate) await accessTemplateService.update(editingTemplate.id, request, serverId);
        setEditingTemplate(null);
        await loadData();
    };

    const makeDefault = async (template: AccessTemplateVM) => {
        setBusy(true);
        try {
            await accessTemplateService.update(template.id, templateRequest(template.name, template.description ?? '', true, template), serverId);
            await loadData();
        } catch (err) {
            await dialog.alert({ title: 'Default not changed', message: resolveReason(err) ?? 'Could not make this the default template.' });
        } finally {
            setBusy(false);
        }
    };

    const deleteTemplate = async (template: AccessTemplateVM) => {
        const onIt = template.accountCount === 0
            ? ''
            : ` The ${template.accountCount === 1 ? 'account on it keeps its' : `${template.accountCount} accounts on it keep their`} access, with no template.`;
        const confirmed = await dialog.confirm({
            title: `Delete ${template.name}?`,
            message: `The template goes away.${onIt}${template.isDefault ? ' New accounts get every library, Discover, the release calendar and subtitle downloads until you make another template the default.' : ''}`,
            confirmText: 'Delete',
            tone: 'danger',
        });
        if (!confirmed) return;
        setBusy(true);
        try {
            await accessTemplateService.remove(template.id, serverId);
            await loadData();
        } catch (err) {
            await dialog.alert({ title: 'Template not deleted', message: resolveReason(err) ?? 'Could not delete the template.' });
        } finally {
            setBusy(false);
        }
    };

    const showTemplateAccounts = (template: AccessTemplateVM) => {
        setAccountFilters(current => ({ key: current.key + 1, filters: { template: template.id } }));
        navigate(usersTabPath('accounts', serverId));
    };

    const handleAccessSave = async (grant: AccessGrant) => {
        if (!openUser) return;
        try {
            await userService.updateUserAccess(openUser.id, grant, serverId);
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
    const hasLiveTv = iptvPlaylists.length > 0;

    return (
        <div data-vora-page="">
            <PageHeader
                title="Users & Access"
                description="Who has an account, what each one can reach, and how new people sign up."
                actions={
                    <>
                        <Link to={resolveAdminPath('/admin/sign-in-providers', serverId)} className={buttonClass()}>Sign-in providers</Link>
                        <Button type="button" onClick={() => setAddingUser(true)} variant="primary">Add user</Button>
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
                            key={accountFilters.key}
                            users={users}
                            libraries={libraries}
                            templates={templates}
                            hasLiveTv={hasLiveTv}
                            currentAccountId={currentAccountId}
                            busy={busy}
                            initialFilters={accountFilters.filters}
                            onOpen={user => setOpenUserId(user.id)}
                            onTurnOff={turnOff}
                            onTurnOn={turnOn}
                            onDelete={remove}
                            onApplyTemplate={applyTemplate}
                        />
                    )
                )}

                {tab === 'templates' && (
                    loading ? (
                        <div className="vora-skeleton h-32" />
                    ) : (
                        <AccessTemplatesPanel
                            templates={templates}
                            libraries={libraries}
                            hasLiveTv={hasLiveTv}
                            busy={busy}
                            onNew={() => setEditingTemplate('new')}
                            onEdit={setEditingTemplate}
                            onMakeDefault={makeDefault}
                            onDelete={deleteTemplate}
                            onShowAccounts={showTemplateAccounts}
                        />
                    )
                )}

                {tab === 'sign-up' && (
                    <div className="space-y-8">
                        <SignUpCard serverId={serverId} templates={templates} templatesPath={usersTabPath('templates', serverId)} onInvitationSent={() => setInvitationsKey(k => k + 1)} />
                        <InvitationsPanel serverId={serverId} templates={templates} refreshKey={invitationsKey} />
                    </div>
                )}
            </div>

            {openUser && (
                <AccountPanel
                    user={openUser}
                    libraries={libraries}
                    iptvPlaylists={iptvPlaylists}
                    templates={templates}
                    serverId={serverId}
                    serverApprovalMode={approvalMode}
                    isSelf={openUser.id === currentAccountId}
                    busy={busy}
                    escapeCloses={!childModalOpen}
                    onClose={() => setOpenUserId(null)}
                    onEditAccess={() => setEditingAccess(true)}
                    onApplyTemplate={template => applyTemplate(template, [openUser])}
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
                    templateName={templateOf(openUser, templates)?.name ?? null}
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
                <AddUserModal serverId={serverId} templates={templates} onClose={() => setAddingUser(false)} onCreated={() => { void loadData(); }} />
            )}
            {editingTemplate && (
                <AccessTemplateModal
                    template={editingTemplate === 'new' ? null : editingTemplate}
                    libraries={libraries}
                    iptvPlaylists={iptvPlaylists}
                    onSave={saveTemplate}
                    onClose={() => setEditingTemplate(null)}
                />
            )}
        </div>
    );
}
