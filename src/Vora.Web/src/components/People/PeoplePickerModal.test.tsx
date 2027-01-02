import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { videoPeopleService } from '../../api/Media/videoPeopleService';
import PeoplePickerModal from './PeoplePickerModal';

const people = [{ id: 'a', name: 'Ada Salt', videoCount: 5 }, { id: 'b', name: 'Ben Reed', videoCount: 1 }];
const onClose = vi.fn();
const onSaved = vi.fn();

const person = (name: string) => screen.findByRole('checkbox', { name: new RegExp(name) });

describe('PeoplePickerModal', () => {
    beforeEach(() => {
        vi.restoreAllMocks();
        onClose.mockClear();
        onSaved.mockClear();
        vi.spyOn(videoPeopleService, 'getPeople').mockResolvedValue(people);
    });

    it('starts with who is in the video and saves only what changed', async () => {
        const change = vi.spyOn(videoPeopleService, 'changePeople').mockResolvedValue();
        render(<PeoplePickerModal purpose="set" videoIds={['v']} inVideo={[people[1]]} serverId="s1" onClose={onClose} onSaved={onSaved} />);

        expect(await person('Ben Reed')).toBeChecked();
        expect(screen.getAllByRole('checkbox')[0]).toBe(await person('Ben Reed'));
        fireEvent.click(await person('Ben Reed'));
        fireEvent.click(await person('Ada Salt'));
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(onClose).toHaveBeenCalled());
        expect(change).toHaveBeenCalledWith({ mediaItemIds: ['v'], addPersonIds: ['a'], removePersonIds: ['b'] }, 's1');
        expect(onSaved).toHaveBeenCalledTimes(1);
    });

    it('creates and ticks somebody by typing a name', async () => {
        const create = vi.spyOn(videoPeopleService, 'createPerson').mockResolvedValue({ id: 'c', name: 'Cleo Marsh', videoCount: 0 });
        render(<PeoplePickerModal purpose="add" videoIds={['v', 'w']} onClose={onClose} onSaved={onSaved} />);
        await person('Ada Salt');

        const search = screen.getByRole('searchbox');
        fireEvent.change(search, { target: { value: 'Cleo Marsh' } });
        fireEvent.keyDown(search, { key: 'Enter' });

        expect(await person('Cleo Marsh')).toBeChecked();
        expect(create).toHaveBeenCalledWith('Cleo Marsh', undefined);
        expect(search).toHaveValue('');
        expect(screen.getByRole('button', { name: 'Add' })).toBeEnabled();
    });

    it('offers only the people in the picked videos when removing', async () => {
        const change = vi.spyOn(videoPeopleService, 'changePeople').mockResolvedValue();
        render(<PeoplePickerModal purpose="remove" choices={[people[0]]} videoIds={['v', 'w']} onClose={onClose} onSaved={onSaved} />);

        expect(screen.getAllByRole('checkbox')).toHaveLength(1);
        expect(screen.getByRole('button', { name: 'Remove' })).toBeDisabled();
        fireEvent.click(await person('Ada Salt'));
        fireEvent.click(screen.getByRole('button', { name: 'Remove' }));

        await waitFor(() => expect(change).toHaveBeenCalledWith({ mediaItemIds: ['v', 'w'], addPersonIds: [], removePersonIds: ['a'] }, undefined));
    });
});
