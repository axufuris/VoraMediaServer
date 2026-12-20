namespace Vora.Plugins.Dtos;

public class SeriesFactsDto
{
    public string? SeriesType { get; set; }
    public string? Status { get; set; }
    public List<SeriesGenreDto> Genres { get; set; } = new();
    public int? NumberOfSeasons { get; set; }
    public int? NumberOfEpisodes { get; set; }
    public List<SeriesSeasonDto> Seasons { get; set; } = new();
}

public class SeriesGenreDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class SeriesSeasonDto
{
    public int SeasonNumber { get; set; }
    public int? EpisodeCount { get; set; }
}
