using Vora.Domain.Entities.SmartLists;
using Vora.Domain.Enums;

namespace Vora.Application.SmartLists;

public sealed record SmartListDefault(
    string Key,
    Guid Id,
    string Title,
    SmartListSource Source,
    SmartListSortBy SortBy,
    int MaxItems,
    int DisplayOrder,
    string FilterRulesJson)
{
    public SmartList ToEntity() => new()
    {
        Id = Id,
        Title = Title,
        Source = Source,
        DefaultKey = Key,
        SortBy = SortBy,
        MaxItems = MaxItems,
        DisplayOrder = DisplayOrder,
        FilterRulesJson = FilterRulesJson,
        ShowOnHomepage = true,
        ShowToFriends = true
    };
}

public static class SmartListDefaults
{
    public static IReadOnlyList<SmartListDefault> All { get; } =
    [
        new("continue-listening", Guid.Parse("b6d59416-23e5-40eb-9fff-925561301eff"), "Continue Listening",
            SmartListSource.ContinueListening, SmartListSortBy.DateAddedDesc, 10, 0, "{}"),
        new("continue-reading", Guid.Parse("4f0b2a57-9c1e-4d7a-8a35-6e2f1d90c7b4"), "Continue Reading",
            SmartListSource.ContinueReading, SmartListSortBy.DateAddedDesc, 10, 0, "{}"),
        new("next-in-your-series", Guid.Parse("e3a8c1d2-5f47-4b69-9a0e-7c16d2b84f35"), "Next in Your Series",
            SmartListSource.NextInSeries, SmartListSortBy.DateAddedDesc, 20, 0, "{\"mediaTypes\":[\"Book\",\"Audiobook\"]}"),
        new("recently-released-movies-episodes", Guid.Parse("73c33c2c-1fe6-4885-875e-481a1dac5462"), "Recently Released Movies & Episodes",
            SmartListSource.Library, SmartListSortBy.ReleaseDateDesc, 20, 1, "{\"mediaTypes\":[\"Movie\",\"Episode\"]}"),
        new("recently-added-movies-shows", Guid.Parse("17ddede2-2de0-42b8-9b33-32708b4d29b8"), "Recently Added Movies & Shows",
            SmartListSource.Library, SmartListSortBy.DateAddedDesc, 20, 2, "{\"mediaTypes\":[\"Movie\",\"TvShow\",\"Season\",\"Episode\"]}"),
        new("popular-movies-shows", Guid.Parse("ae950037-af38-4747-a566-bc9e25cb03ef"), "Popular Movies & Shows",
            SmartListSource.Library, SmartListSortBy.Popular, 20, 3, "{\"mediaTypes\":[\"Movie\",\"TvShow\"]}"),
        new("recently-released-movies", Guid.Parse("ebbefd92-4232-4cae-9c5d-2134943b8bf8"), "Recently Released Movies",
            SmartListSource.Library, SmartListSortBy.ReleaseDateDesc, 20, 4, "{\"mediaTypes\":[\"Movie\"]}"),
        new("recently-added-movies", Guid.Parse("c88d6c8a-57ea-4b24-a7be-3f2638a38aca"), "Recently Added Movies",
            SmartListSource.Library, SmartListSortBy.DateAddedDesc, 20, 5, "{\"mediaTypes\":[\"Movie\"]}"),
        new("recently-released-episodes", Guid.Parse("58424b85-b6da-4a9c-8204-e364f1319508"), "Recently Released Episodes",
            SmartListSource.Library, SmartListSortBy.ReleaseDateDesc, 20, 6, "{\"mediaTypes\":[\"Episode\"]}"),
        new("recently-added-shows", Guid.Parse("dfc420d4-421c-4e14-aec4-a5bedefd2f2e"), "Recently Added Shows",
            SmartListSource.Library, SmartListSortBy.DateAddedDesc, 20, 7, "{\"mediaTypes\":[\"TvShow\"]}"),
        new("favorite-channels", Guid.Parse("80d62ff0-9b1a-4381-a03a-2595af4b1d9d"), "Favorite Channels",
            SmartListSource.FavoriteChannels, SmartListSortBy.TitleAsc, 30, 8, "{}"),
        new("recent-recordings", Guid.Parse("1cca6bf0-87a6-4186-82a0-1d1efce4e6b8"), "Recent Recordings",
            SmartListSource.RecentRecordings, SmartListSortBy.DateAddedDesc, 20, 9, "{}"),
        new("recently-added-music", Guid.Parse("666c043f-f0f7-47f8-810b-8b0d5afcaeb9"), "Recently Added Music",
            SmartListSource.RecentlyAddedMusic, SmartListSortBy.DateAddedDesc, 20, 10, "{}"),
        new("new-podcast-episodes", Guid.Parse("2133070b-8810-4b2e-9514-619a682b04b1"), "New Podcast Episodes",
            SmartListSource.NewPodcastEpisodes, SmartListSortBy.DateAddedDesc, 20, 11, "{\"unwatchedOnly\":true,\"days\":14}"),
        new("favorite-stations", Guid.Parse("ee067d88-cd48-4382-8b05-1f75b39020eb"), "Favorite Radio Stations",
            SmartListSource.FavoriteStations, SmartListSortBy.TitleAsc, 30, 12, "{}"),
        new("new-from-your-favorites", Guid.Parse("0d9b6f2e-83a4-4c57-b1e8-45f7a9c03d61"), "New from Your Favorites",
            SmartListSource.NewFromFavorites, SmartListSortBy.DateAddedDesc, 20, 13, "{\"mediaTypes\":[\"Book\",\"Audiobook\",\"ComicIssue\"],\"days\":90}"),
        new("recently-added-books", Guid.Parse("7a42e5b9-1c60-4fd3-8e97-b3d05c6f1a28"), "Recently Added Books",
            SmartListSource.Reading, SmartListSortBy.DateAddedDesc, 20, 14, "{\"mediaTypes\":[\"Book\"]}"),
        new("new-audiobooks", Guid.Parse("c5f81e03-6b2d-4a94-97c5-e0284dba7f16"), "New Audiobooks",
            SmartListSource.Reading, SmartListSortBy.DateAddedDesc, 20, 15, "{\"mediaTypes\":[\"Audiobook\"]}"),
        new("new-comics", Guid.Parse("29d7b4a6-e0f3-4518-a6cb-18f5937e2c04"), "New Comics",
            SmartListSource.Reading, SmartListSortBy.DateAddedDesc, 20, 16, "{\"mediaTypes\":[\"ComicIssue\"]}"),
        new("popular-books", Guid.Parse("94e60c7f-2ab8-4d31-b05d-6fc3e81a9572"), "Popular Books",
            SmartListSource.Reading, SmartListSortBy.Popular, 20, 17, "{\"mediaTypes\":[\"Book\",\"Audiobook\"]}"),
        new("for-you-in-books", Guid.Parse("09a78a2c-6038-4f29-808f-1d36b91b0c89"), "For You in Books",
            SmartListSource.ReadingForYou, SmartListSortBy.DateAddedDesc, 20, 18, "{\"mediaTypes\":[\"Book\"]}"),
        new("for-you-in-audiobooks", Guid.Parse("2427a654-a87d-4e8c-9b7a-448dbece73a2"), "For You in Audiobooks",
            SmartListSource.ReadingForYou, SmartListSortBy.DateAddedDesc, 20, 19, "{\"mediaTypes\":[\"Audiobook\"]}"),
        new("for-you-in-comics", Guid.Parse("76778eef-6e15-4af8-8054-ea06eb7d9610"), "For You in Comics",
            SmartListSource.ReadingForYou, SmartListSortBy.DateAddedDesc, 20, 20, "{\"mediaTypes\":[\"ComicSeries\"]}")
    ];
}
