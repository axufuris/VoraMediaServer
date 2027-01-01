import type { FavoriteKind } from '../../api/Favorites/favoriteService';
import { useFavorites } from '../../hooks/useFavorites';
import { HeartIcon } from '../Client/Primitives/ActionIcons';
import { HeroIconButton } from '../Client/Primitives/DetailHero';

export default function HeroFavorite({ kind, id, serverId }: { kind: FavoriteKind; id: string; serverId?: string }) {
    const { favorites, isFavorite, toggle } = useFavorites(serverId);
    if (!favorites) return null;
    const favorite = isFavorite(kind, id);
    return (
        <HeroIconButton label={favorite ? 'Remove from favorites' : 'Add to favorites'} active={favorite} onClick={() => { void toggle(kind, id); }}>
            <HeartIcon size={20} filled={favorite} />
        </HeroIconButton>
    );
}
