import { useEffect, useState, type SyntheticEvent } from 'react';
import { useNavigate } from 'react-router-dom';
import { chooseOfflineProfile, downloadsBridge } from '../../offline/offlineMode';
import { listSavedProfiles, type SavedProfile } from '../../offline/savedProfiles';
import { askForServer, useServerReturn } from '../../offline/serverReturn';
import type { PinAnswer } from '../../desktop/desktopBridge';
import Button from '../Client/Primitives/Button';
import PinPrompt from './PinPrompt';
import ProfileTile from './ProfileTile';

const waitLine = (seconds: number): string => {
    const minutes = Math.ceil(seconds / 60);
    return `Too many wrong tries. Try again in ${minutes} ${minutes === 1 ? 'minute' : 'minutes'}.`;
};

const problemOf = (answer: PinAnswer): string => {
    if (answer.kind === 'unknown') return "Connect to your server once and enter this profile's PIN to use it offline.";
    if (answer.kind === 'wait') return waitLine(answer.waitSeconds);
    return answer.kind === 'wrong' && answer.waitSeconds > 0 ? waitLine(answer.waitSeconds) : 'Incorrect PIN. Please try again.';
};

export default function OfflineProfiles() {
    const navigate = useNavigate();
    const { isBack, isAsking } = useServerReturn();
    const [profiles, setProfiles] = useState<SavedProfile[] | null>(null);
    const [asked, setAsked] = useState<SavedProfile | null>(null);
    const [pin, setPin] = useState('');
    const [problem, setProblem] = useState<string | null>(null);

    useEffect(() => {
        listSavedProfiles().then(setProfiles).catch(error => {
            console.error('Failed to read the profiles on this device', error);
            setProfiles([]);
        });
    }, []);

    const open = (profile: SavedProfile) => {
        chooseOfflineProfile(profile.id);
        void navigate('/downloads', { replace: true });
    };

    const pick = (profile: SavedProfile) => {
        if (!profile.hasPin) {
            open(profile);
            return;
        }
        setPin('');
        setProblem(null);
        setAsked(profile);
    };

    const enter = async (event: SyntheticEvent) => {
        event.preventDefault();
        if (!asked || !pin) return;
        const answer = await downloadsBridge()?.checkPin(asked.id, pin).catch((): PinAnswer => ({ kind: 'unknown' }));
        if (!answer) return;
        if (answer.kind === 'right') open(asked);
        else {
            setPin('');
            setProblem(problemOf(answer));
        }
    };

    if (!profiles) return null;

    return (
        <>
            {profiles.length > 0
                ? <div className="relative flex flex-wrap justify-center gap-8 max-w-4xl">
                    {profiles.map(profile => <ProfileTile key={profile.id} name={profile.name} hasPin={profile.hasPin} onClick={() => pick(profile)} />)}
                </div>
                : <p className="relative m-0 text-center">You&apos;re offline, and nothing is downloaded on this device.</p>}
            <div className="relative mt-12 flex flex-col items-center gap-3 text-sm text-[var(--vora-text-muted)]">
                {isBack
                    ? <><p role="status" className="m-0">Your server is back.</p><Button type="button" variant="primary" onClick={() => downloadsBridge()?.goOnline()}>Go online</Button></>
                    : <>{profiles.length > 0 && <p className="m-0">You&apos;re offline. These profiles have downloads on this device.</p>}<Button type="button" disabled={isAsking} onClick={() => { void askForServer(); }}>{isAsking ? 'Trying…' : 'Try again'}</Button></>}
            </div>
            {asked && <PinPrompt message={`Enter the PIN for ${asked.name}`} pin={pin} problem={problem} onPinChange={setPin} onSubmit={event => { void enter(event); }} onCancel={() => setAsked(null)} />}
        </>
    );
}
