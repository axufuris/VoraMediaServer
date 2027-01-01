import Button from '../Client/Primitives/Button';
import IconButton from '../Client/Primitives/IconButton';

export default function HistoryButton({ label, onClick }: { label: string; onClick: () => void }) {
    return (
        <>
            <Button type="button" size="sm" className="max-md:hidden" onClick={onClick}>{label}</Button>
            <IconButton type="button" shape="square" surface="raised" className="h-10 w-10 md:hidden" aria-label={label} onClick={onClick}>
                <svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><path d="M3 12a9 9 0 1 0 3-6.7L3 8" /><path d="M3 3v5h5" /><path d="M12 7v5l3 2" /></svg>
            </IconButton>
        </>
    );
}
