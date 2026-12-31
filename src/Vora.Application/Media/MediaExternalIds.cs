using System.ComponentModel;

namespace Vora.Application.Media;

public class MediaExternalIds
{
    [Description("Its id on TMDB (themoviedb.org).")]
    public string? TmdbId { get; set; }
    [Description("Its id on TVDB (thetvdb.com).")]
    public string? TvdbId { get; set; }
    [Description("Its id on IMDb, such as tt1160419.")]
    public string? ImdbId { get; set; }
}
