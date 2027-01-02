import { useMemo } from 'react';
import { useNavigate } from 'react-router-dom';
import { comicService, type ComicIssueItem, type ComicSeriesItem } from '../../api/Comics/comicService';
import { useDialog } from '../../dialogs';
import { useFavorites } from '../../hooks/useFavorites';
import { PLAYLIST_PARAM } from '../../hooks/useNextInPlaylist';
import { issueStarted, readLabel } from '../../utils/comicLabels';
import { menuAction, menuSeparator, type MenuEntry } from '../Client/Primitives/menuEntries';
import { isOffline } from '../../offline/offlineMode';
import { comicSeriesDownload } from '../Downloads/downloadTargets';
import { useDownloadActions } from '../Downloads/useDownloadActions';
import { collectionEntry, useAddToCollection } from '../Collections/addToCollection';
import { useAddToPlaylist } from '../Collections/addToPlaylist';

type MarkedSeries = Pick<ComicSeriesItem, 'id' | 'issues' | 'unread' | 'title'> & { libraryId?: string };
type MarkedIssue = Pick<ComicIssueItem, 'id' | 'seriesId' | 'title' | 'coverUrl' | 'readingOrder' | 'progress' | 'isFinished'> & { libraryId?: string; seriesTitle?: string };

export interface ComicActions {
    read: (issueId: string, versionId?: string) => void;
    readSeries: (seriesId: string) => Promise<void>;
    openIssue: (issueId: string) => void;
    editPanels: (issueId: string, versionId?: string) => void;
    openSeries: (seriesId: string) => void;
    markIssue: (issueId: string, finished: boolean) => Promise<boolean>;
    markSeries: (seriesId: string, finished: boolean, throughIssueId?: string) => Promise<boolean>;
    startOver: (issueId: string) => Promise<void>;
    hide: (issueId: string) => Promise<boolean>;
    seriesMarks: (series: MarkedSeries) => MenuEntry[];
    seriesMenu: (series: MarkedSeries) => MenuEntry[];
    issueMarks: (issue: MarkedIssue, downloadComesLater?: boolean) => MenuEntry[];
    issueMenu: (issue: MarkedIssue) => MenuEntry[];
}

const ofVersion = (versionId?: string) => versionId ? `?${new URLSearchParams({ version: versionId })}` : '';

export function useComicActions(serverId?: string, onChanged?: () => void, playlistId?: string): ComicActions {
    const navigate = useNavigate();
    const dialog = useDialog();
    const { menuFor: favoriteEntries } = useFavorites(serverId);
    const addToPlaylist = useAddToPlaylist();
    const addToCollection = useAddToCollection();
    const downloads = useDownloadActions(serverId);

    return useMemo<ComicActions>(() => {
        const root = serverId ? `/server/${serverId}` : '';
        const attempt = async (work: () => Promise<void>, title: string): Promise<boolean> => {
            try {
                await work();
                return true;
            } catch (error) {
                console.error(title, error);
                await dialog.alert({ title, message: 'Please try again.', tone: 'danger' });
                return false;
            }
        };
        const change = (request: () => Promise<object | void>) => attempt(async () => {
            await request();
            onChanged?.();
        }, 'Could not save that');

        const download = (issue: MarkedIssue) => downloads.menuFor({ id: issue.id, type: 'Comic', title: issue.title, line: issue.seriesTitle, coverUrl: issue.coverUrl });

        const actions: ComicActions = {
            read: (issueId, versionId) => {
                const query = new URLSearchParams({ ...(versionId && { version: versionId }), ...(playlistId && { [PLAYLIST_PARAM]: playlistId }) }).toString();
                void navigate(`${root}/read-comic/${issueId}${query && `?${query}`}`);
            },
            readSeries: async seriesId => {
                await attempt(async () => {
                    const { upNext } = await comicService.getSeries(seriesId, serverId);
                    if (upNext) actions.read(upNext.issue.id);
                    else actions.openSeries(seriesId);
                }, 'Could not open the series');
            },
            editPanels: (issueId, versionId) => { void navigate(`${root}/edit-panels/${issueId}${ofVersion(versionId)}`); },
            openIssue: issueId => { void navigate(`${root}/comic/${issueId}`); },
            openSeries: seriesId => { void navigate(`${root}/comic-series/${seriesId}`); },
            markIssue: (issueId, finished) => change(() => (finished ? comicService.markFinished : comicService.markUnfinished)(issueId, serverId)),
            markSeries: (seriesId, finished, throughIssueId) => change(() => comicService.markSeries(seriesId, finished, throughIssueId, serverId)),
            startOver: async issueId => {
                if (await change(() => comicService.startOver(issueId, serverId))) actions.read(issueId);
            },
            hide: issueId => change(() => comicService.hideFromContinueReading(issueId, serverId)),
            seriesMarks: series => [
                ...(series.unread > 0 || series.issues === 0 ? [menuAction('read-all', 'Mark all as read', () => { void actions.markSeries(series.id, true); })] : []),
                ...(series.unread < series.issues || series.issues === 0 ? [menuAction('unread-all', 'Mark all as unread', () => { void actions.markSeries(series.id, false); })] : []),
                ...(addToCollection && series.libraryId ? [collectionEntry(addToCollection, { id: series.id, libraryId: series.libraryId, serverId })] : []),
                ...downloads.groupMenuFor(comicSeriesDownload(series.id, series.title, serverId)),
            ],
            seriesMenu: series => [
                menuAction('read', 'Read', () => { void actions.readSeries(series.id); }),
                menuAction('open', 'Go to series', () => actions.openSeries(series.id)),
                menuSeparator('marks'),
                ...actions.seriesMarks(series),
                ...favoriteEntries('titles', series.id),
            ],
            issueMarks: (issue, downloadComesLater) => [
                issue.isFinished
                    ? menuAction('unread', 'Mark as unread', () => { void actions.markIssue(issue.id, false); })
                    : menuAction('finished', 'Mark as read', () => { void actions.markIssue(issue.id, true); }),
                ...(!isOffline() && issue.readingOrder > 0 ? [menuAction('through', 'Mark this and earlier as read', () => { void actions.markSeries(issue.seriesId, true, issue.id); })] : []),
                ...(!isOffline() && (issueStarted(issue) || issue.isFinished) ? [menuAction('start-over', 'Start over', () => { void actions.startOver(issue.id); })] : []),
                ...(!isOffline() && addToPlaylist ? [menuAction('playlist', 'Add to playlist…', () => addToPlaylist({ id: issue.id, kind: 'comics', serverId }))] : []),
                ...(!isOffline() && addToCollection && issue.libraryId ? [collectionEntry(addToCollection, { id: issue.id, libraryId: issue.libraryId, serverId })] : []),
                ...(downloadComesLater ? [] : download(issue)),
            ],
            issueMenu: issue => [
                menuAction('read', readLabel(issue), () => actions.read(issue.id)),
                menuAction('open', 'Go to issue', () => actions.openIssue(issue.id)),
                menuSeparator('marks'),
                ...actions.issueMarks(issue, true),
                ...(isOffline() ? [] : favoriteEntries('titles', issue.id)),
                ...download(issue),
            ],
        };
        return actions;
    }, [addToCollection, addToPlaylist, dialog, downloads, favoriteEntries, navigate, onChanged, playlistId, serverId]);
}
