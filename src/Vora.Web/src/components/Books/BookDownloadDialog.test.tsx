import { fireEvent, render, screen, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { BookDownloads } from '../../api/Books/bookDownloadService';
import BookDownloadDialog from './BookDownloadDialog';

const service = vi.hoisted(() => ({ get: vi.fn(), getUrl: vi.fn(), send: vi.fn(), saveEReader: vi.fn() }));
vi.mock('../../api/Books/bookDownloadService', () => ({ bookDownloadService: service }));

const downloads = (change: Partial<BookDownloads> = {}): BookDownloads => ({
    title: 'The Lighthouse',
    files: [
        { id: 'kindle', format: 'azw3', sizeBytes: 2048, hasEpubCopy: true, canSend: true },
        { id: 'comic', format: 'cbz', sizeBytes: 4096, hasEpubCopy: false, canSend: false },
    ],
    eReader: { isEmailReady: true, address: 'sam@kindle.test', sentFrom: 'vora@example.test' },
    ...change,
});

const show = async (change?: Partial<BookDownloads>) => {
    service.get.mockResolvedValue(downloads(change));
    render(<BookDownloadDialog itemId="book" title="The Lighthouse" serverId="home" onClose={vi.fn()} />);
    return within(await screen.findByRole('list', { name: 'Files' })).getAllByRole('listitem');
};

describe('BookDownloadDialog', () => {
    beforeEach(() => vi.resetAllMocks());

    it('offers an EPUB copy of a Kindle book, and sending only for what an e-reader takes', async () => {
        const [kindle, comic] = await show();

        expect(within(kindle).getAllByRole('button').map(button => button.textContent)).toEqual(['Download AZW3', 'Download as EPUB', 'Send to e-reader']);
        expect(within(comic).getAllByRole('button').map(button => button.textContent)).toEqual(['Download CBZ']);
    });

    it('downloads through an address the server signs', async () => {
        const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
        service.getUrl.mockResolvedValue('http://home.test/file');
        await show();

        fireEvent.click(screen.getByRole('button', { name: 'Download as EPUB' }));

        expect(await screen.findByRole('status')).toHaveTextContent('The download has started.');
        expect(service.getUrl).toHaveBeenCalledWith('book', 'kindle', true, 'home');
        expect(click).toHaveBeenCalledOnce();
        click.mockRestore();
    });

    it('says why a book was not sent', async () => {
        service.send.mockRejectedValue(new Error('This file is too large.'));
        await show();

        fireEvent.click(screen.getByRole('button', { name: 'Send to e-reader' }));

        expect(await screen.findByRole('alert')).toHaveTextContent("Couldn't send the book: This file is too large.");
    });

    it('asks for an address before it offers to send', async () => {
        service.saveEReader.mockResolvedValue({ isEmailReady: true, address: 'sam@kindle.test', sentFrom: 'vora@example.test' });
        await show({ eReader: { isEmailReady: true, address: null, sentFrom: 'vora@example.test' } });
        expect(screen.queryByRole('button', { name: 'Send to e-reader' })).toBeNull();

        fireEvent.change(screen.getByLabelText("Your e-reader's email address"), { target: { value: ' sam@kindle.test ' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        expect(await screen.findByRole('button', { name: 'Send to e-reader' })).toBeEnabled();
        expect(service.saveEReader).toHaveBeenCalledWith('sam@kindle.test', 'home');
    });

    it('says nothing about sending on a server without email', async () => {
        await show({ eReader: { isEmailReady: false, address: 'sam@kindle.test', sentFrom: null } });

        expect(screen.queryByRole('button', { name: 'Send to e-reader' })).toBeNull();
        expect(screen.queryByLabelText("Your e-reader's email address")).toBeNull();
    });
});
