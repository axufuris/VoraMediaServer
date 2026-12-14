using Vora.Domain.Enums;

namespace Vora.Application.Media;

public static class TrailerPicks
{
    public static TrailerPickVM For(string type, int? seasonNumber, bool reachedSeason, IReadOnlyList<MediaExtraVM> extras, IReadOnlyList<MediaVideoVM> videos)
    {
        var own = Trailers.Of(extras, videos, fromShow: false);
        if (type != "Season") return Pick(own.File, own.FileOption, own.LinkOption);

        var show = Trailers.Of(extras, videos, fromShow: true);
        if (reachedSeason) return Pick(own.File ?? show.File, own.FileOption, show.FileOption, own.LinkOption, show.LinkOption);

        var neverSpoils = seasonNumber == 1;
        return Pick(show.File ?? (neverSpoils ? own.File : null), show.FileOption, show.LinkOption, own.FileOption, own.LinkOption);
    }

    private static TrailerPickVM Pick(MediaExtraVM? backdrop, params TrailerOptionVM?[] button) => new()
    {
        BackdropExtraId = backdrop?.Id,
        Button = button.OfType<TrailerOptionVM>().ToList()
    };

    private sealed record Trailers(MediaExtraVM? File, MediaVideoVM? Link)
    {
        public static Trailers Of(IReadOnlyList<MediaExtraVM> extras, IReadOnlyList<MediaVideoVM> videos, bool fromShow)
        {
            var links = videos.Where(video => video.FromShow == fromShow).ToList();
            return new Trailers(
                extras.FirstOrDefault(extra => extra.FromShow == fromShow && extra.ExtraType == MediaExtraType.Trailer),
                links.FirstOrDefault(video => video.Type == "Trailer") ?? links.FirstOrDefault());
        }

        public TrailerOptionVM? FileOption => File == null ? null : new TrailerOptionVM { ExtraId = File.Id };
        public TrailerOptionVM? LinkOption => Link == null ? null : new TrailerOptionVM { VideoKey = Link.VideoKey };
    }
}
