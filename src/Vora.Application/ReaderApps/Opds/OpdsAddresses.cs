using System.Globalization;

namespace Vora.Application.ReaderApps.Opds;

public static class OpdsRelations
{
    public const string Acquisition = "http://opds-spec.org/acquisition";
    public const string Image = "http://opds-spec.org/image";
    public const string Thumbnail = "http://opds-spec.org/image/thumbnail";
    public const string Stream = "http://vaemendis.net/opds-pse/stream";
}

public sealed record OpdsAddresses(string Base, string Version)
{
    public const string Root = "/opds";

    public string Feed(string path, int page = 1)
    {
        var address = Base + Root + Version + (path.Length == 0 ? string.Empty : "/" + path);
        return page <= 1 ? address : string.Create(CultureInfo.InvariantCulture, $"{address}{(path.Contains('?') ? '&' : '?')}page={page}");
    }

    public string Shared(string path) => $"{Base}{Root}/{path}";

    public string Picture(string url, int width) =>
        string.Create(CultureInfo.InvariantCulture, $"{Base}/api/artwork/thumb?src={Uri.EscapeDataString(url)}&w={width}&kind=poster");
}
