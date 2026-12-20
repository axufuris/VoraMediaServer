export interface RatingProviderFields {
    thirdPartyRating1ProviderId?: string;
    thirdPartyRating2ProviderId?: string;
    moreRatingProviderIds?: string[];
}

export const ratingProviderList = (fields: RatingProviderFields): string[] =>
    [fields.thirdPartyRating1ProviderId, fields.thirdPartyRating2ProviderId, ...(fields.moreRatingProviderIds ?? [])]
        .filter((id): id is string => !!id);

export const ratingProviderFields = (list: string[]): Required<RatingProviderFields> => ({
    thirdPartyRating1ProviderId: list[0] ?? '',
    thirdPartyRating2ProviderId: list[1] ?? '',
    moreRatingProviderIds: list.slice(2),
});
