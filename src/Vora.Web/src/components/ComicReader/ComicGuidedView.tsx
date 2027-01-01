import type { RefObject } from 'react';
import { prefersReducedMotion } from '../../utils/reducedMotion';
import ComicPageImage from './ComicPageImage';
import type { ComicReaderPage, PageSize } from './comicPages';
import { cameraOn, type ComicPanel } from './guidedView';
import SpokenMark from './SpokenMark';
import { usePageGestures, type TurnSide } from './usePageGestures';

interface ComicGuidedViewProps {
    viewRef: RefObject<HTMLDivElement | null>;
    view: PageSize;
    page: ComicReaderPage;
    size: PageSize;
    panel: ComicPanel | null;
    spoken?: ComicPanel | null;
    onTurn: (side: TurnSide) => void;
    onTap: () => void;
    onMeasured: (size: PageSize) => void;
    onFailed?: (page: number) => void;
}

const NOTHING = () => undefined;
const MOVE = 'duration-[420ms] ease-[cubic-bezier(0.4,0,0.2,1)]';

export default function ComicGuidedView({ viewRef, view, page, size, panel, spoken, onTurn, onTap, onMeasured, onFailed }: ComicGuidedViewProps) {
    usePageGestures(viewRef, {
        zoom: 1, wheelZooms: false, canSwipe: true, hasEdges: true,
        onZoom: NOTHING, onPinchStart: NOTHING, onPinch: NOTHING, onPinchEnd: NOTHING,
        onTurn, onTap, onDoubleTap: NOTHING,
    });

    const whole = cameraOn(null, size, view);
    const camera = cameraOn(panel, size, view);
    const moves = !prefersReducedMotion();
    const { left, top, width, height } = panel ?? { left: 0, top: 0, width: 1, height: 1 };

    return (
        <div className="relative h-full w-full overflow-hidden">
            <div
                key={page.index}
                data-guided-page=""
                className={`absolute left-0 top-0 origin-top-left ${moves ? `transition-transform ${MOVE}` : ''}`}
                style={{ width: whole.width, height: whole.height, transform: `translate(${camera.x}px, ${camera.y}px) scale(${whole.width > 0 ? camera.width / whole.width : 1})` }}
            >
                <ComicPageImage key={page.address} page={page} size={whole} onMeasured={onMeasured} onFailed={onFailed}>
                    {spoken && <SpokenMark place={spoken} enlarged={whole.width > 0 ? camera.width / whole.width : 1} onShown={NOTHING} />}
                </ComicPageImage>
                <div aria-hidden="true" className="pointer-events-none absolute inset-0 overflow-visible">
                    <div
                        className={`absolute shadow-[0_0_0_200vmax_var(--vora-bg-canvas)] ${moves ? `transition-[left,top,width,height,opacity] ${MOVE}` : ''}`}
                        style={{ left: `${left * 100}%`, top: `${top * 100}%`, width: `${width * 100}%`, height: `${height * 100}%`, opacity: panel ? 0.82 : 0 }}
                    />
                </div>
            </div>
        </div>
    );
}
