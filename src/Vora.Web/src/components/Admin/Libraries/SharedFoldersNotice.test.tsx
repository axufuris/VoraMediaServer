import { beforeEach, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { libraryAdminService, type SharedFolderVM } from '../../../api/Media/libraryAdminService';
import SharedFoldersNotice from './SharedFoldersNotice';

vi.mock('../../../api/Media/libraryAdminService', () => ({ libraryAdminService: { findSharedFolders: vi.fn() } }));

const shared: SharedFolderVM = { libraryId: 'music', libraryName: 'My Music', libraryType: 'Music', folderPath: '/media/music/spoken', otherFolderPath: '/media/music', overlap: 'Inside' };

const show = async (found: SharedFolderVM) => {
    vi.mocked(libraryAdminService.findSharedFolders).mockResolvedValue([found]);
    const elsewhere = vi.fn();
    const here = vi.fn();
    render(<SharedFoldersNotice type="Audiobook" folderPaths={[found.folderPath]} leftOutElsewhere={[]} onLeaveOutElsewhere={elsewhere} onLeaveOutHere={here} serverId="s1" />);
    await screen.findByRole('list', { name: 'Folders another library reads too' });
    return { elsewhere, here };
};

beforeEach(() => vi.clearAllMocks());

it('offers to leave a folder inside another library out of that library', async () => {
    const { elsewhere, here } = await show(shared);

    fireEvent.click(screen.getByRole('checkbox', { name: /Leave this folder out of “My Music” when I save/ }));

    expect(elsewhere).toHaveBeenCalledWith([{ libraryId: 'music', folderPath: '/media/music/spoken' }]);
    expect(here).not.toHaveBeenCalled();
});

it('leaves a folder of another library out of this one', async () => {
    const { here } = await show({ ...shared, folderPath: '/media', overlap: 'Around' });

    fireEvent.click(screen.getByRole('checkbox', { name: 'Leave that folder out of this library' }));

    expect(here).toHaveBeenCalledWith('/media/music');
});

it('only explains when both read the very same folder', async () => {
    await show({ ...shared, folderPath: '/media/music', overlap: 'Same' });

    expect(screen.queryByRole('checkbox')).not.toBeInTheDocument();
});
