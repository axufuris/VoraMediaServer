using System.Linq.Expressions;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Media;

public static class BestVersion
{
    // VideoResolution.Height in a form the database can sort by: with the names
    // spelled as line counts, a longer label is the larger picture.
    public static Expression<Func<MediaItem, string?>> Resolution { get; } =
        item => item.MediaParts
            .Select(part => new
            {
                part.Id,
                part.Resolution,
                Lines = part.Resolution == null ? string.Empty
                    : part.Resolution.ToLower().Contains("4k") || part.Resolution.ToLower().Contains("uhd") ? "2160p"
                    : part.Resolution.ToLower().Contains("8k") ? "4320p"
                    : part.Resolution.ToLower() == "sd" ? "480p"
                    : part.Resolution.ToLower()
            })
            .OrderByDescending(part => part.Lines.Length)
            .ThenByDescending(part => part.Lines)
            .ThenBy(part => part.Id)
            .Select(part => part.Resolution)
            .FirstOrDefault();
}
