import { useEffect, useState } from 'react';
import { bookService, type UnreadableFile } from '../../api/Books/bookService';
import LibraryFileList from './LibraryFileList';

interface UnreadableFilesProps {
    libraryId: string;
    serverId?: string;
    version: number;
}

export default function UnreadableFiles({ libraryId, serverId, version }: UnreadableFilesProps) {
    const [files, setFiles] = useState<UnreadableFile[]>([]);

    useEffect(() => {
        let current = true;
        bookService.getUnreadableFiles(libraryId, serverId)
            .then(found => { if (current) setFiles(found); })
            .catch(error => console.error('Failed to load the files that could not be read', error));
        return () => { current = false; };
    }, [libraryId, serverId, version]);

    const title = files.length === 1 ? "1 file couldn't be read" : `${files.length.toLocaleString()} files couldn't be read`;
    return (
        <LibraryFileList
            title={title}
            note={`${title}, so ${files.length === 1 ? 'it is' : 'they are'} not in this library.`}
            help="Vora tries a file again when it changes."
            files={files.map(file => ({ key: file.id, path: file.filePath, detail: file.reason }))}
        />
    );
}
