import { beforeEach, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { libraryAdminService, type BookNamePreviewVM } from '../../../api/Media/libraryAdminService';
import BookFileNamesFields from './BookFileNamesFields';

vi.mock('../../../api/Media/libraryAdminService', () => ({ libraryAdminService: { previewBookFileNames: vi.fn() } }));

const preview: BookNamePreviewVM = {
    titlesFound: 3,
    moreFilesThanChecked: false,
    readByPattern: 1,
    readAutomatically: 1,
    titleOnly: 1,
    automaticReadsDifferently: 1,
    files: [
        { path: 'stray.epub', outcome: 'TitleOnly', title: 'stray' },
        { path: 'Ada Example/Night Roads/02 - The Lantern.epub', outcome: 'Pattern', title: 'The Lantern', author: 'Ada Example', series: 'Night Roads', number: '2' },
    ],
};

const show = (props: Partial<Parameters<typeof BookFileNamesFields>[0]> = {}) => {
    const changed = vi.fn();
    render(<BookFileNamesFields type="EBook" folderPaths={['/media/books']} excludeFilters={['.part']} onScannerRegexChange={changed} serverId="s1" {...props} />);
    return changed;
};

beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(libraryAdminService.previewBookFileNames).mockResolvedValue(preview);
});

it('checks the files with the pattern in the box and shows what was read', async () => {
    show({ scannerRegex: '(?<Title>.+)' });

    fireEvent.click(screen.getByRole('button', { name: 'Check my files' }));

    expect(await screen.findByText('Found 3 titles: 1 read by your pattern, 1 read automatically, 1 only give a title.')).toBeInTheDocument();
    expect(libraryAdminService.previewBookFileNames).toHaveBeenCalledWith({ type: 'EBook', folderPaths: ['/media/books'], scannerRegex: '(?<Title>.+)', excludeFilters: ['.part'] }, 's1');
    expect(screen.getByRole('cell', { name: 'Night Roads #2' })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('checkbox', { name: 'Only those that only give a title' }));
    expect(screen.queryByRole('cell', { name: 'The Lantern' })).not.toBeInTheDocument();
});

it('goes back to Automatic when that reads the names better', async () => {
    const changed = show({ scannerRegex: '(?<Title>.+)' });
    fireEvent.click(screen.getByRole('button', { name: 'Check my files' }));

    fireEvent.click(await screen.findByRole('button', { name: 'Use Automatic' }));

    expect(changed).toHaveBeenLastCalledWith(undefined);
    expect(screen.getByText('The pattern changed since this check. Check again to see what it does.')).toBeInTheDocument();
});

it('names the groups a comic pattern can have', () => {
    show({ type: 'Comic' });

    expect(screen.getByRole('radio', { name: /Custom pattern.*needs a Series group/ })).not.toBeChecked();
    expect(screen.queryByLabelText('Pattern')).not.toBeInTheDocument();
});

it('needs a folder first', () => {
    show({ folderPaths: [] });

    expect(screen.getByRole('button', { name: 'Check my files' })).toBeDisabled();
});
