import { useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { GearIcon } from '../../components/Client/Primitives/ActionIcons';
import Button from '../../components/Client/Primitives/Button';
import EmptyState from '../../components/Client/Primitives/EmptyState';
import IconButton from '../../components/Client/Primitives/IconButton';
import { menuAction, type MenuEntry } from '../../components/Client/Primitives/menuEntries';
import PageHeader from '../../components/Client/Primitives/PageHeader';
import SectionHeader from '../../components/Client/Primitives/SectionHeader';
import { useOpenedMenu } from '../../components/Comics/useOpenedMenu';
import { countLine, groupsOf, isActive, isUnfinished, LOCKED_LINE, pageNotice, queuedStatus, statusOf } from '../../components/Downloads/downloadLabels';
import DownloadRow from '../../components/Downloads/DownloadRow';
import DownloadSettingsDialog from '../../components/Downloads/DownloadSettingsDialog';
import DownloadSpaceBar from '../../components/Downloads/DownloadSpaceBar';
import NoticeBar from '../../components/Downloads/NoticeBar';
import { useDownloadActions } from '../../components/Downloads/useDownloadActions';
import { useDownloads } from '../../components/Downloads/useDownloads';
import { usePlayer } from '../../contexts/usePlayer';
import { useDialog } from '../../dialogs';
import { renderNavIcon } from '../../layouts/parts/navIcons';
import { isSound, isVideo, isEpisodeState, type DownloadedTitle, type DownloadType } from '../../offline/downloadInfo';
import { clearDownloadNotice, getNewerFile, keepDownloading, pauseDownload, syncDownloads } from '../../offline/downloadManager';
import { isOffline, savedFileAddress } from '../../offline/offlineMode';
import { askForServer, useServerReturn } from '../../offline/serverReturn';
import { mediaService } from '../../api/Media/mediaService';
import { podcastService } from '../../api/Podcasts/podcastService';
import { mediaPath } from '../../utils/mediaPath';
import { bookPlayable, savedEpisodePlayable, savedRecordingPlayable, savedTrackPlayable, savedVideoPlayable } from '../../utils/playables';

const runInTurn = async (titles: DownloadedTitle[], change: (id: string) => Promise<void>) => {
    for (const { info } of titles) await change(info.id);
};

const PLAYED_HERE: readonly DownloadType[] = ['Track', 'Podcast', 'Recording'];

const hasPage = (type: DownloadType): boolean => !PLAYED_HERE.includes(type);

const startLabel = (type: DownloadType): string => (isVideo(type) || !hasPage(type) ? 'Play' : isSound(type) ? 'Listen' : 'Read');

const ignoreFailure = (work: Promise<void>, what: string) => { work.catch(error => console.error(what, error)); };

export default function DownloadsPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();
    const dialog = useDialog();
    const { playMedia, playQueue } = usePlayer();
    const downloads = useDownloads();
    const { titles, queue, keptShows, space, isLocked, isLoaded, notice } = downloads;
    const { remove, keepMenuFor } = useDownloadActions(serverId);
    const { openMenu, menu } = useOpenedMenu();
    const { isBack, isAsking } = useServerReturn();
    const [settingUp, setSettingUp] = useState(false);
    const [openGroups, setOpenGroups] = useState<readonly string[]>([]);

    const offline = isOffline();
    const root = serverId ? `/server/${serverId}` : '';
    const unfinished = titles.filter(isUnfinished).sort((a, b) => Number(b.download.state === 'saving') - Number(a.download.state === 'saving') || a.download.addedAt.localeCompare(b.download.addedAt));
    const active = titles.filter(isActive);
    const paused = titles.filter(({ download }) => download.state === 'paused' && download.hold === 'person');
    const warning = pageNotice(downloads, offline);

    const openPage = (type: DownloadType, id: string, seasonId?: string) => {
        if (isVideo(type)) void navigate(offline ? `${root}/media/${id}` : mediaPath({ id, type, seasonId }, serverId));
        else void navigate(`${root}/${type === 'Comic' ? 'comic' : 'book'}/${id}`);
    };
    const select = (title: DownloadedTitle) => {
        const { info, download } = title;
        if (isLocked && download.state === 'saved') void dialog.alert({ title: info.title, message: `${LOCKED_LINE}.` });
        else if (!hasPage(info.type)) { if (download.state === 'saved') begin(title); }
        else if (!offline || download.state === 'saved') openPage(info.type, info.id, info.seasonId);
    };
    const begin = (title: DownloadedTitle) => {
        const { info } = title;
        if (info.type === 'Track') {
            const songs = groupsOf(titles).find(group => group.titles.includes(title))?.titles ?? [title];
            playQueue(songs.map(song => savedTrackPlayable(song.info, coverOf(song), serverId)), songs.indexOf(title));
        } else if (info.type === 'Podcast') void playEpisode(title);
        else if (isVideo(info.type)) void playVideo(title);
        else if (info.type === 'Audiobook') playMedia(bookPlayable({ id: info.id, title: info.title, authors: info.line, coverUrl: coverOf(title) }, serverId));
        else void navigate(`${root}/${info.type === 'Comic' ? 'read-comic' : 'read'}/${info.id}`);
    };
    const playVideo = async ({ info, state }: DownloadedTitle) => {
        try {
            if (info.type === 'Recording') {
                playMedia(await savedRecordingPlayable(info, serverId));
                return;
            }
            const at = state && isEpisodeState(state) && !state.isFinished ? state.positionSeconds : 0;
            playMedia(await savedVideoPlayable(await mediaService.getMediaItem(info.id, serverId), at, serverId));
        } catch (error) {
            console.error('Failed to play a downloaded video', error);
            await dialog.alert({ title: 'Could not play this video', message: 'Please try again.', tone: 'danger' });
        }
    };
    const playEpisode = async (title: DownloadedTitle) => {
        try {
            playMedia(savedEpisodePlayable(title, coverOf(title), await podcastService.resolveEpisodeAudio(title.info.id, serverId), serverId));
        } catch (error) {
            console.error('Failed to play a downloaded episode', error);
            await dialog.alert({ title: 'Could not play this episode', message: 'Please try again.', tone: 'danger' });
        }
    };
    const coverOf = ({ info, download }: DownloadedTitle) =>
        !offline ? info.coverUrl : info.coverName && download.state === 'saved' ? savedFileAddress(download.profileId, download.key, info.coverName) : null;

    const stopKeeping = ({ keptFor }: { keptFor?: string }): MenuEntry[] => keepMenuFor(keptShows.find(({ id }) => id === keptFor) ?? null);

    const menuOf = (title: DownloadedTitle): MenuEntry[] => {
        const { info, download } = title;
        const stopped = download.state === 'failed' || download.hold === 'address';
        return [
            ...(download.state === 'saved' && !isLocked ? [menuAction('start', startLabel(info.type), () => begin(title))] : []),
            ...(isActive(title) ? [menuAction('pause', 'Pause download', () => ignoreFailure(pauseDownload(info.id), 'Failed to pause a download'))] : []),
            ...(download.state === 'paused' && !stopped && !offline ? [menuAction('resume', 'Resume download', () => ignoreFailure(keepDownloading(info.id), 'Failed to resume a download'))] : []),
            ...(stopped && !offline ? [menuAction('again', 'Try again', () => ignoreFailure(keepDownloading(info.id), 'Failed to try a download again'))] : []),
            ...(download.state === 'saved' && info.serverState === 'Newer' && !offline ? [menuAction('newer', 'Get the newer file', () => ignoreFailure(getNewerFile(info.id), 'Failed to get the newer file'))] : []),
            ...stopKeeping(info),
            menuAction('remove', 'Remove download', () => { void remove([info.id], info.title); }),
        ];
    };

    const row = (title: DownloadedTitle) => (
        <DownloadRow
            key={title.download.key}
            type={title.info.type}
            title={title.info.title}
            line={title.info.line}
            status={statusOf(title, isLocked)}
            bytes={title.download.state === 'saving' ? undefined : title.download.state === 'saved' ? title.download.savedBytes : title.download.totalBytes}
            cover={coverOf(title)}
            dimmed={isLocked && title.download.state === 'saved'}
            entries={menuOf(title)}
            onSelect={() => select(title)}
            openMenu={openMenu}
        />
    );

    const noticeButton = warning?.action === 'retry'
        ? <Button type="button" disabled={isAsking} onClick={() => { void (offline ? askForServer() : syncDownloads()); }}>{isAsking ? 'Trying…' : 'Try again'}</Button>
        : warning?.action === 'change-space' ? <Button type="button" onClick={() => setSettingUp(true)}>Change</Button> : undefined;
    const isEmpty = titles.length === 0 && queue.length === 0;

    return (
        <div className="min-h-full pb-20">
            <PageHeader
                title="Downloads"
                actions={
                    <>
                        {active.length > 0 && !offline && <Button type="button" onClick={() => ignoreFailure(runInTurn(active, pauseDownload), 'Failed to pause the downloads')}>Pause all</Button>}
                        {active.length === 0 && paused.length > 0 && !offline && <Button type="button" onClick={() => ignoreFailure(runInTurn(paused, keepDownloading), 'Failed to resume the downloads')}>Resume all</Button>}
                        <IconButton type="button" aria-label="Download settings" title="Download settings" className="h-10 w-10" onClick={() => setSettingUp(true)}><GearIcon size={20} /></IconButton>
                    </>
                }
            />
            <div className="space-y-8 px-8 max-md:px-4">
                {notice && <NoticeBar action={<Button type="button" onClick={clearDownloadNotice}>OK</Button>}>{notice}</NoticeBar>}
                {warning && !(offline && isBack) && <NoticeBar action={noticeButton}>{warning.text}</NoticeBar>}
                {space && <DownloadSpaceBar space={space} />}
                {(queue.length > 0 || unfinished.length > 0) && (
                    <section>
                        <SectionHeader title="Downloading" underline />
                        <div className="space-y-1">
                            {unfinished.map(row)}
                            {queue.map(queued => (
                                <DownloadRow
                                    key={queued.id}
                                    type={queued.type}
                                    title={queued.title}
                                    line={queued.line}
                                    status={queuedStatus(queued)}
                                    cover={queued.coverUrl ?? null}
                                    entries={[
                                        ...(queued.problem !== null && !offline ? [menuAction('again', 'Try again', () => ignoreFailure(keepDownloading(queued.id), 'Failed to try a download again'))] : []),
                                        ...stopKeeping(queued),
                                        menuAction('remove', 'Remove download', () => { void remove([queued.id], queued.title); }),
                                    ]}
                                    onSelect={() => { if (!offline && hasPage(queued.type)) openPage(queued.type, queued.id); }}
                                    openMenu={openMenu}
                                />
                            ))}
                        </div>
                    </section>
                )}
                {titles.length > unfinished.length && (
                    <section>
                        <SectionHeader title="On this device" underline />
                        <div className="space-y-1">
                            {groupsOf(titles).map(group => {
                                if (group.title === null) return group.titles.map(row);
                                const isOpen = openGroups.includes(group.id);
                                const [first] = group.titles;
                                return (
                                    <div key={group.id}>
                                        <DownloadRow
                                            type={first.info.type}
                                            title={group.title}
                                            line={countLine(group.titles.map(({ info }) => info.type))}
                                            status={isLocked ? statusOf(first, true) : undefined}
                                            bytes={group.bytes}
                                            cover={coverOf(first)}
                                            dimmed={isLocked}
                                            expanded={isOpen}
                                            trailing={<svg aria-hidden="true" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.25" strokeLinecap="round" strokeLinejoin="round" className={`shrink-0 transition-transform ${isOpen ? 'rotate-180' : ''}`}><path d="M6 9l6 6 6-6" /></svg>}
                                            entries={[...stopKeeping(group.titles.find(({ info }) => info.keptFor)?.info ?? {}), menuAction('remove', 'Remove downloads', () => { void remove(group.titles.map(({ info }) => info.id), group.title ?? ''); })]}
                                            onSelect={() => setOpenGroups(open => (isOpen ? open.filter(id => id !== group.id) : [...open, group.id]))}
                                            openMenu={openMenu}
                                        />
                                        {isOpen && <div className="ml-8 space-y-1 max-md:ml-4">{group.titles.map(row)}</div>}
                                    </div>
                                );
                            })}
                        </div>
                    </section>
                )}
                {isLoaded && isEmpty && (
                    <EmptyState
                        icon={renderNavIcon('downloads', 'h-12 w-12')}
                        title="Nothing downloaded yet"
                        description="Choose Download in a title's menu to keep it on this device and use it without your server."
                    />
                )}
            </div>
            {menu}
            {settingUp && <DownloadSettingsDialog onClose={() => setSettingUp(false)} />}
        </div>
    );
}
