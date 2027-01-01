namespace Vora.Application.Comics.Panels;

public readonly record struct ComicPanel(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public double Area => Width * Height;

    public double SharedWith(ComicPanel other) =>
        Math.Max(0, Math.Min(Right, other.Right) - Math.Max(Left, other.Left)) * Math.Max(0, Math.Min(Bottom, other.Bottom) - Math.Max(Top, other.Top));
}

public interface IComicPanelFinder
{
    IReadOnlyList<ComicPanel> Find(Stream picture);
}
