import { useEffect } from 'react';
import { usePlayer } from '../../contexts/usePlayer';
import Button from '../../components/Client/Primitives/Button';
import { serverVault } from '../../utils/serverVault';

const openServerId = (serverId?: string) => serverId || serverVault.getActiveServer()?.id;

interface OutsideHoursScreenProps {
    message?: string | null;
    serverId?: string;
    onSwitchProfile: () => void;
    onSignOut?: () => void;
}

export default function OutsideHoursScreen({ message, serverId, onSwitchProfile, onSignOut }: OutsideHoursScreenProps) {
    const { currentMedia, closePlayer } = usePlayer();
    const isPlayingFromHere = !!currentMedia && openServerId(currentMedia.serverId) === openServerId(serverId);

    useEffect(() => {
        if (isPlayingFromHere) closePlayer();
    }, [isPlayingFromHere, closePlayer]);

    return (
        <div data-vora-client="" className="flex flex-col h-screen bg-[var(--vora-bg-canvas)] text-[var(--vora-text-primary)] items-center justify-center p-8 text-center z-50">
            <svg className="w-24 h-24 text-[var(--vora-accent-500)] mb-6" fill="none" stroke="currentColor" viewBox="0 0 24 24" aria-hidden="true"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={1.5} d="M12 8v4l3 3m6-3a9 9 0 11-18 0 9 9 0 0118 0z" /></svg>
            <h1 className="text-4xl font-bold mb-4">Outside allowed hours</h1>
            <p className="text-[var(--vora-text-muted)] text-lg mb-8 max-w-md">{message || "This profile can't use Vora right now."} You can also switch to another profile.</p>
            <div className="flex flex-wrap justify-center gap-4">
                <Button onClick={onSwitchProfile}>Switch Profile</Button>
                {onSignOut && <Button onClick={onSignOut}>Sign Out of Client</Button>}
            </div>
        </div>
    );
}
