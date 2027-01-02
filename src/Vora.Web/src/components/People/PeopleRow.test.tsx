import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { videoPeopleService } from '../../api/Media/videoPeopleService';
import { DialogProvider } from '../../dialogs';
import { StorageKeys } from '../../utils/storageKeys';
import PeopleRow from './PeopleRow';

const ada = { id: 'a', name: 'Ada Salt' };
const onChanged = vi.fn();

const show = (people = [ada]) => render(<DialogProvider><MemoryRouter><PeopleRow videoId="v" people={people} serverId="s1" onChanged={onChanged} /></MemoryRouter></DialogProvider>);

describe('PeopleRow', () => {
    beforeEach(() => {
        vi.restoreAllMocks();
        localStorage.clear();
    });

    it('lets everybody look and only admins add', () => {
        const { unmount } = show();
        expect(screen.getByRole('button', { name: /Ada Salt/ })).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: /Add people/ })).toBeNull();
        unmount();

        expect(show([]).container).toBeEmptyDOMElement();

        localStorage.setItem(StorageKeys.isServerAdmin, 'true');
        show([]);
        expect(screen.getByRole('button', { name: /Add people/ })).toBeInTheDocument();
    });

    it("has a person's actions on right-click", async () => {
        localStorage.setItem(StorageKeys.isServerAdmin, 'true');
        const change = vi.spyOn(videoPeopleService, 'changePeople').mockResolvedValue();
        show();

        fireEvent.contextMenu(screen.getByRole('button', { name: /Ada Salt/ }));
        expect(screen.getAllByRole('menuitem').map(item => item.textContent)).toEqual(['Edit person…', 'Merge with…', 'Remove from this video', 'Delete person…']);
        fireEvent.click(screen.getByRole('menuitem', { name: 'Remove from this video' }), { detail: 0 });

        await waitFor(() => expect(change).toHaveBeenCalledWith({ mediaItemIds: ['v'], addPersonIds: [], removePersonIds: ['a'] }, 's1'));
        expect(onChanged).toHaveBeenCalled();
    });
});
