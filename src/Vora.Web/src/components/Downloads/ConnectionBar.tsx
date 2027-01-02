import { useEffect, useRef, useState } from 'react';
import { SERVER_SILENT } from '../../api/client';
import { downloadsBridge, isOffline } from '../../offline/offlineMode';
import { serverAnswers, useServerReturn } from '../../offline/serverReturn';
import Button from '../Client/Primitives/Button';
import NoticeBar from './NoticeBar';
import { useDownloads } from './useDownloads';

const LOOK_AGAIN_MS = 15_000;
const PLACE = 'mx-6 mt-4 max-md:mx-3';

export default function ConnectionBar() {
    return isOffline() ? <BackOnline /> : <UseDownloads />;
}

function BackOnline() {
    const { isBack } = useServerReturn();
    if (!isBack) return null;
    return (
        <NoticeBar className={PLACE} action={<Button type="button" variant="primary" onClick={() => downloadsBridge()?.goOnline()}>Go online</Button>}>
            Your server is back.
        </NoticeBar>
    );
}

function UseDownloads() {
    const { titles } = useDownloads();
    const [isSilent, setIsSilent] = useState(false);
    const looking = useRef(false);
    const hasSaved = titles.some(({ download }) => download.state === 'saved');

    useEffect(() => {
        if (!hasSaved) return;
        const look = () => {
            if (looking.current) return;
            looking.current = true;
            void serverAnswers().then(answers => {
                looking.current = false;
                setIsSilent(!answers);
            });
        };
        window.addEventListener('offline', look);
        window.addEventListener(SERVER_SILENT, look);
        const timer = isSilent ? window.setInterval(look, LOOK_AGAIN_MS) : 0;
        return () => {
            window.removeEventListener('offline', look);
            window.removeEventListener(SERVER_SILENT, look);
            window.clearInterval(timer);
        };
    }, [hasSaved, isSilent]);

    if (!isSilent || !hasSaved) return null;
    return (
        <NoticeBar className={PLACE} action={<Button type="button" variant="primary" onClick={() => { void downloadsBridge()?.goOffline(); }}>Use downloads</Button>}>
            Your server isn&apos;t answering. You can use your downloads until it is back.
        </NoticeBar>
    );
}
