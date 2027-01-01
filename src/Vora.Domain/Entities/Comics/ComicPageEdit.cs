using System.Text.Json.Serialization;

namespace Vora.Domain.Entities.Comics;

public class ComicPageEdit
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ComicIssueId { get; set; }
    public virtual ComicIssue? ComicIssue { get; set; }

    public required string PageName { get; set; }
    public int PageWidth { get; set; }
    public int PageHeight { get; set; }

    public List<ComicPanel>? Panels { get; set; }
    public bool? IsCredits { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public readonly record struct ComicPanel(double Left, double Top, double Width, double Height)
{
    [JsonIgnore]
    public double Right => Left + Width;

    [JsonIgnore]
    public double Bottom => Top + Height;

    [JsonIgnore]
    public double Area => Width * Height;

    public double SharedWith(ComicPanel other) =>
        Math.Max(0, Math.Min(Right, other.Right) - Math.Max(Left, other.Left)) * Math.Max(0, Math.Min(Bottom, other.Bottom) - Math.Max(Top, other.Top));
}
