import { describe, it, expect, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import RatingProvidersField from './RatingProvidersField';
import type { PluginOptionVM } from '../../../api/System/pluginAdminService';
import type { RatingProviderFields } from './ratingProviderList';

const option = (id: string, name: string): PluginOptionVM => ({ id, name, providerName: name } as PluginOptionVM);

const providers = [
    option('omdb_imdb', 'OMDb - IMDb'),
    option('mdblist_rotten_tomatoes', 'MDbList - Rotten Tomatoes'),
    option('tmdb_rating', 'TMDB'),
    option('omdb_metacritic', 'OMDb - Metacritic'),
];

const renderField = (value: RatingProviderFields) => {
    const onChange = vi.fn<(next: Required<RatingProviderFields>) => void>();
    render(<RatingProvidersField value={value} providers={providers} onChange={onChange} />);
    return { onChange };
};

describe('RatingProvidersField', () => {
    it('lists the first two ratings and the ones after them in order', () => {
        renderField({ thirdPartyRating1ProviderId: 'omdb_imdb', thirdPartyRating2ProviderId: 'mdblist_rotten_tomatoes', moreRatingProviderIds: ['tmdb_rating'] });

        expect(screen.getByLabelText('Rating 1')).toHaveValue('omdb_imdb');
        expect(screen.getByLabelText('Rating 2')).toHaveValue('mdblist_rotten_tomatoes');
        expect(screen.getByLabelText('Rating 3')).toHaveValue('tmdb_rating');
    });

    it('adds the next unused provider after the last rating', () => {
        const { onChange } = renderField({ thirdPartyRating1ProviderId: 'omdb_imdb', thirdPartyRating2ProviderId: 'mdblist_rotten_tomatoes' });

        fireEvent.click(screen.getByRole('button', { name: 'Add rating' }));

        expect(onChange).toHaveBeenCalledWith({
            thirdPartyRating1ProviderId: 'omdb_imdb',
            thirdPartyRating2ProviderId: 'mdblist_rotten_tomatoes',
            moreRatingProviderIds: ['tmdb_rating'],
        });
    });

    it('moves a rating up into the first two slots', () => {
        const { onChange } = renderField({ thirdPartyRating1ProviderId: 'omdb_imdb', thirdPartyRating2ProviderId: 'mdblist_rotten_tomatoes', moreRatingProviderIds: ['tmdb_rating'] });

        fireEvent.click(screen.getByRole('button', { name: 'Move rating 3 up' }));

        expect(onChange).toHaveBeenCalledWith({
            thirdPartyRating1ProviderId: 'omdb_imdb',
            thirdPartyRating2ProviderId: 'tmdb_rating',
            moreRatingProviderIds: ['mdblist_rotten_tomatoes'],
        });
    });

    it('removing the first rating makes the next one the main rating', () => {
        const { onChange } = renderField({ thirdPartyRating1ProviderId: 'omdb_imdb', thirdPartyRating2ProviderId: 'mdblist_rotten_tomatoes' });

        fireEvent.click(screen.getByRole('button', { name: 'Remove rating 1' }));

        expect(onChange).toHaveBeenCalledWith({
            thirdPartyRating1ProviderId: 'mdblist_rotten_tomatoes',
            thirdPartyRating2ProviderId: '',
            moreRatingProviderIds: [],
        });
    });

    it('offers only providers not already in the list, and no Add once every one is used', () => {
        renderField({ thirdPartyRating1ProviderId: 'omdb_imdb', thirdPartyRating2ProviderId: 'mdblist_rotten_tomatoes', moreRatingProviderIds: ['tmdb_rating', 'omdb_metacritic'] });

        const options = Array.from(screen.getByLabelText('Rating 3').querySelectorAll('option')).map(o => o.textContent);
        expect(options).toEqual(['TMDB']);
        expect(screen.getByRole('button', { name: 'Add rating' })).toBeDisabled();
    });

    it('says when the library has no ratings', () => {
        renderField({});

        expect(screen.getByText('No third-party ratings.')).toBeInTheDocument();
    });
});
