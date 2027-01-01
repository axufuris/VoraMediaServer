import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { expect, it, vi } from 'vitest';
import type { MisnamedComicFile } from '../../api/Comics/comicService';
import MisnamedFiles from './MisnamedFiles';

const getMisnamedFiles = vi.hoisted(() => vi.fn());
vi.mock('../../api/Comics/comicService', () => ({ comicService: { getMisnamedFiles } }));

const misnamed = (changes: Partial<MisnamedComicFile> = {}): MisnamedComicFile => ({
    issueId: 'i3', seriesId: 's1', filePath: '/comics/Harbor Watch (1963) 003.cbz', filedAs: 'Harbor Watch #3', volumeNumber: 2, volumeYear: 1999, sharesItsNumber: false, ...changes,
});

const show = () => render(<MemoryRouter><MisnamedFiles libraryId="lib-1" version={1} /></MemoryRouter>);

it('lists the files with where Vora put them', async () => {
    getMisnamedFiles.mockResolvedValue([misnamed(), misnamed({ issueId: 'i1', filePath: '/comics/Harbor Watch (1963) 001 (2).cbz', filedAs: 'Harbor Watch #1: Extra', sharesItsNumber: true })]);
    show();

    expect(await screen.findByText('2 files have a name that looks wrong. Vora placed them by what is inside.')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /^Show files/ }));

    expect(screen.getByText('/comics/Harbor Watch (1963) 003.cbz').nextSibling).toHaveTextContent('Shown as Harbor Watch #3, volume 2 (1999)');
    expect(screen.getByText('/comics/Harbor Watch (1963) 001 (2).cbz').nextSibling).toHaveTextContent('Another comic has the same number. Shown as Harbor Watch #1: Extra');
    expect(screen.getByRole('link', { name: 'Harbor Watch #3' })).toHaveAttribute('href', '/comic/i3');
});

it('shows nothing when every name is right', async () => {
    getMisnamedFiles.mockResolvedValue([]);
    const { container } = show();

    await vi.waitFor(() => expect(getMisnamedFiles).toHaveBeenCalledWith('lib-1', undefined));
    expect(container).toBeEmptyDOMElement();
});
