import FinishedBook from '../Books/FinishedBook';
import { useBookUpNext } from '../Books/useBookUpNext';

export default function FinishedEbook({ bookId, title, serverId }: { bookId: string; title: string; serverId?: string }) {
    return <FinishedBook title={title} upNext={useBookUpNext(bookId, serverId, true)} serverId={serverId} />;
}
