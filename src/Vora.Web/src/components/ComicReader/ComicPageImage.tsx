import { useState, type ReactNode } from 'react';
import Button from '../Client/Primitives/Button';
import { isKnown, type ComicReaderPage, type PageSize } from './comicPages';

interface ComicPageImageProps {
    page: ComicReaderPage;
    size: PageSize;
    wanted?: boolean;
    onMeasured: (size: PageSize) => void;
    onFailed?: (page: number) => void;
    children?: ReactNode;
}

type Loading = 'waiting' | 'shown' | 'failed';

export default function ComicPageImage({ page, size, wanted = true, onMeasured, onFailed, children }: ComicPageImageProps) {
    const [loading, setLoading] = useState<Loading>('waiting');
    const [attempt, setAttempt] = useState(0);
    const number = page.index + 1;
    const isSharper = loading === 'shown' && page.sharpAddress !== undefined && size.width * window.devicePixelRatio > (page.sharpFrom ?? Infinity);

    const retry = () => {
        setLoading('waiting');
        setAttempt(count => count + 1);
    };

    return (
        <div className="relative shrink-0 overflow-hidden" style={{ width: size.width, height: size.height }}>
            {loading !== 'shown' && (
                <div className="absolute inset-0 flex flex-col items-center justify-center gap-3 bg-[var(--vora-bg-sunken)] p-4 text-center text-sm text-[var(--vora-text-muted)]">
                    {loading === 'failed'
                        ? <><p role="alert">Couldn't load page {number}.</p><Button type="button" size="sm" onClick={retry}>Retry</Button></>
                        : <span aria-hidden="true">{number}</span>}
                </div>
            )}
            {wanted && loading !== 'failed' && (
                <img
                    key={attempt}
                    src={page.address}
                    alt={`Page ${number}`}
                    draggable={false}
                    onLoad={event => {
                        const { naturalWidth, naturalHeight } = event.currentTarget;
                        if (!isKnown(page) && naturalWidth > 0) onMeasured({ width: naturalWidth, height: naturalHeight });
                        setLoading('shown');
                    }}
                    onError={() => {
                        setLoading('failed');
                        onFailed?.(page.index);
                    }}
                    className="relative block h-full w-full select-none"
                />
            )}
            {isSharper && <img src={page.sharpAddress} alt="" draggable={false} className="absolute inset-0 h-full w-full select-none" />}
            {loading === 'shown' && children}
        </div>
    );
}
