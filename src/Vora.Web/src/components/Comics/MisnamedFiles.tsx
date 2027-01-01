import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { comicService, type MisnamedComicFile } from '../../api/Comics/comicService';
import LibraryFileList from '../Books/LibraryFileList';
import { issuePath } from './comicPaths';

interface MisnamedFilesProps {
    libraryId: string;
    serverId?: string;
    version: number;
}

const volumeOf = (file: MisnamedComicFile): string => {
    if (file.volumeNumber == null) return file.volumeYear == null ? '' : ` (${file.volumeYear})`;
    return `, volume ${file.volumeNumber}${file.volumeYear == null ? '' : ` (${file.volumeYear})`}`;
};

export default function MisnamedFiles({ libraryId, serverId, version }: MisnamedFilesProps) {
    const [files, setFiles] = useState<MisnamedComicFile[]>([]);

    useEffect(() => {
        let current = true;
        comicService.getMisnamedFiles(libraryId, serverId)
            .then(found => { if (current) setFiles(found); })
            .catch(error => console.error('Failed to load the comics with a wrong file name', error));
        return () => { current = false; };
    }, [libraryId, serverId, version]);

    const one = files.length === 1;
    const title = one ? '1 file has a name that looks wrong' : `${files.length.toLocaleString()} files have a name that looks wrong`;
    return (
        <LibraryFileList
            title={title}
            note={`${title}. Vora placed ${one ? 'it' : 'them'} by what is inside.`}
            help="Your files are not changed. Rename a file yourself and it leaves this list at the next scan. To change how a comic is shown, open it and choose Edit."
            files={files.map(file => ({
                key: file.filePath,
                path: file.filePath,
                detail: (
                    <>
                        {file.sharesItsNumber ? 'Another comic has the same number. Shown as ' : 'Shown as '}
                        <Link to={issuePath(file.issueId, serverId)} className="font-semibold text-[var(--vora-text-secondary)] underline">{file.filedAs}</Link>
                        {volumeOf(file)}
                    </>
                ),
            }))}
        />
    );
}
