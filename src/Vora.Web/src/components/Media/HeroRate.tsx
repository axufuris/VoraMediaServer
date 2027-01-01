import { useState } from 'react';
import { mediaService } from '../../api/Media/mediaService';
import { useDialog } from '../../dialogs';
import { StarIcon } from '../Client/Primitives/ActionIcons';
import { HeroIconButton } from '../Client/Primitives/DetailHero';
import RateDialog from '../Client/Primitives/RateDialog';

interface HeroRateProps {
    id: string;
    title: string;
    myRating?: number | null;
    serverId?: string;
    onChanged: () => void;
}

export default function HeroRate({ id, title, myRating, serverId, onChanged }: HeroRateProps) {
    const dialog = useDialog();
    const [rating, setRating] = useState(false);
    const rated = myRating != null;

    const save = async (next: number | null) => {
        try {
            await mediaService.setRating(id, next, serverId);
            onChanged();
        } catch (error) {
            console.error('Failed to save the rating', error);
            await dialog.alert({ title: 'Could not save your rating', message: 'Please try again.', tone: 'danger' });
        }
    };

    return (
        <>
            <HeroIconButton label={rated ? 'Change your rating' : 'Rate'} active={rated} onClick={() => setRating(true)}>
                <StarIcon filled={rated} />
            </HeroIconButton>
            {rating && <RateDialog title={title} value={myRating ?? null} onSave={save} onClose={() => setRating(false)} />}
        </>
    );
}
