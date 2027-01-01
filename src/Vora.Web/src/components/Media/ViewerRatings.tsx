import { VoraRatingBadge } from '../Client/Primitives/RatingBadge';

interface ViewerRatingsProps {
    myRating?: number | null;
    serverAdminRating?: number | null;
    isAdmin: boolean;
}

export default function ViewerRatings({ myRating, serverAdminRating, isAdmin }: ViewerRatingsProps) {
    return (
        <>
            {myRating != null && <VoraRatingBadge value={myRating} label="Your rating" />}
            {serverAdminRating != null && !isAdmin && (
                <div className="flex items-center gap-2">
                    <span className="text-[11px] font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Server admin</span>
                    <VoraRatingBadge value={serverAdminRating} label="Server admin's rating" />
                </div>
            )}
        </>
    );
}
