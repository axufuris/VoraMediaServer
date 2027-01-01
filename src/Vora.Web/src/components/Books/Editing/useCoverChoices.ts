import { useCallback, useEffect, useState, type MouseEvent } from 'react';
import { artworkService, type ArtworkResult } from '../../../api/Media/artworkService';
import { useDialog } from '../../../dialogs';
import { errorDetail } from '../../../utils/apiError';

export function useCoverChoices(itemId: string, serverId?: string) {
    const dialog = useDialog();
    const [covers, setCovers] = useState<ArtworkResult[] | null>(null);

    const load = useCallback(async () => {
        try {
            setCovers(await artworkService.getArtworkOptions(itemId, serverId));
        } catch (error) {
            console.error('Failed to load the covers', error);
            setCovers(known => known ?? []);
        }
    }, [itemId, serverId]);

    useEffect(() => {
        let current = true;
        artworkService.getArtworkOptions(itemId, serverId)
            .then(found => { if (current) setCovers(found); })
            .catch(error => {
                console.error('Failed to load the covers', error);
                if (current) setCovers([]);
            });
        return () => { current = false; };
    }, [itemId, serverId]);

    const attempt = async (work: () => Promise<object | string | void>, title: string) => {
        try {
            await work();
            await load();
        } catch (error) {
            await dialog.alert({ title, message: errorDetail(error, 'Please try again.'), tone: 'danger' });
        }
    };

    return {
        covers,
        upload: (file: File) => attempt(() => artworkService.uploadArtwork(itemId, 'Poster', file, serverId), "Couldn't upload the picture"),
        addUrl: (url: string) => attempt(() => artworkService.addArtworkUrl(itemId, 'Poster', url, serverId), "Couldn't add the picture"),
        remove: async (event: MouseEvent, artworkId: string) => {
            event.stopPropagation();
            if (await dialog.confirm('Delete this picture?')) await attempt(() => artworkService.deleteArtwork(artworkId, serverId), "Couldn't delete the picture");
        },
    };
}
