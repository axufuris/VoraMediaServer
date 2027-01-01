using Vora.Domain.Enums;

namespace Vora.Application.Settings.ViewModels;

public class SetupGuideVM
{
    public const int MaxStepLength = 64;

    public SetupGuideStatus Status { get; set; }
    public string? Step { get; set; }
    public bool MoviesAndShows { get; set; }
    public bool Music { get; set; }
    public bool LiveTv { get; set; }
    public bool InternetRadio { get; set; }
    public bool Podcasts { get; set; }
    public bool HomeVideos { get; set; }
    public bool Ebooks { get; set; }
    public bool Audiobooks { get; set; }
    public bool Comics { get; set; }

    public static SetupGuideVM From(SetupGuideStatus status, string? step, SetupGuideContent content) => new()
    {
        Status = status,
        Step = step,
        MoviesAndShows = content.HasFlag(SetupGuideContent.MoviesAndShows),
        Music = content.HasFlag(SetupGuideContent.Music),
        LiveTv = content.HasFlag(SetupGuideContent.LiveTv),
        InternetRadio = content.HasFlag(SetupGuideContent.InternetRadio),
        Podcasts = content.HasFlag(SetupGuideContent.Podcasts),
        HomeVideos = content.HasFlag(SetupGuideContent.HomeVideos),
        Ebooks = content.HasFlag(SetupGuideContent.Ebooks),
        Audiobooks = content.HasFlag(SetupGuideContent.Audiobooks),
        Comics = content.HasFlag(SetupGuideContent.Comics)
    };

    public SetupGuideContent ToContent() =>
        (MoviesAndShows ? SetupGuideContent.MoviesAndShows : SetupGuideContent.None)
        | (Music ? SetupGuideContent.Music : SetupGuideContent.None)
        | (LiveTv ? SetupGuideContent.LiveTv : SetupGuideContent.None)
        | (InternetRadio ? SetupGuideContent.InternetRadio : SetupGuideContent.None)
        | (Podcasts ? SetupGuideContent.Podcasts : SetupGuideContent.None)
        | (HomeVideos ? SetupGuideContent.HomeVideos : SetupGuideContent.None)
        | (Ebooks ? SetupGuideContent.Ebooks : SetupGuideContent.None)
        | (Audiobooks ? SetupGuideContent.Audiobooks : SetupGuideContent.None)
        | (Comics ? SetupGuideContent.Comics : SetupGuideContent.None);
}
