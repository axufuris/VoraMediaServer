import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { videoPeopleService } from '../../api/Media/videoPeopleService';
import EditPersonModal from './EditPersonModal';

const video = { id: 'v', title: 'Beach Day', type: 'Movie', libraryId: 'l', durationSeconds: 90 };
const onClose = vi.fn();

describe('EditPersonModal', () => {
    beforeEach(() => {
        vi.restoreAllMocks();
        onClose.mockClear();
        URL.createObjectURL = vi.fn(() => 'blob:picture');
        URL.revokeObjectURL = vi.fn();
        vi.spyOn(videoPeopleService, 'getPerson').mockResolvedValue({ id: 'a', name: 'Ada Salt', birthday: '1950-02-03', note: 'Gran', videos: [video] });
        vi.spyOn(videoPeopleService, 'updatePerson').mockResolvedValue();
    });

    const show = async () => {
        render(<EditPersonModal person={{ id: 'a', name: 'Ada Salt' }} serverId="s1" onClose={onClose} onSaved={vi.fn()} />);
        await waitFor(() => expect(screen.getByLabelText('Birthday (optional)')).toHaveValue('1950-02-03'));
    };

    it('saves the details and leaves the photo alone', async () => {
        await show();
        fireEvent.change(screen.getByLabelText('Name'), { target: { value: ' Ada Marsh ' } });
        fireEvent.change(screen.getByLabelText('Note (optional)'), { target: { value: '' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(onClose).toHaveBeenCalled());
        expect(videoPeopleService.updatePerson).toHaveBeenCalledWith('a', { name: 'Ada Marsh', birthday: '1950-02-03', note: null }, 's1');
    });

    it('takes the photo from a moment of a video', async () => {
        const getFrame = vi.spyOn(videoPeopleService, 'getFrame').mockResolvedValue(new Blob(['x']));
        const keep = vi.spyOn(videoPeopleService, 'useVideoFrame').mockResolvedValue('/photo.jpg');
        await show();
        fireEvent.click(screen.getByRole('button', { name: 'Use a video frame…' }));
        fireEvent.change(screen.getByLabelText('Moment in the video'), { target: { value: '12' } });
        expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();

        await waitFor(() => expect(getFrame).toHaveBeenCalledTimes(1));
        const picture = await waitFor(() => {
            const found = document.querySelector('img[src="blob:picture"]');
            if (!found) throw new Error('not yet');
            return found;
        });
        fireEvent.load(picture);
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(keep).toHaveBeenCalledWith('a', 'v', 12, { x: 0, y: 0, width: 1, height: 1 }, 's1'));
    });

    it('shows a picked picture and refuses any other file', async () => {
        await show();
        const pick = (type: string) => fireEvent.change(screen.getByLabelText('Photo file'), { target: { files: [new File(['x'], 'photo', { type })] } });

        pick('image/svg+xml');
        expect(screen.getByRole('alert')).toHaveTextContent('Try a JPEG, PNG or WebP file.');
        expect(document.querySelector('img[src="blob:picture"]')).toBeNull();

        pick('image/png');
        expect(document.querySelector('img[src="blob:picture"]')).not.toBeNull();
        expect(screen.queryByRole('alert')).toBeNull();
    });
});
