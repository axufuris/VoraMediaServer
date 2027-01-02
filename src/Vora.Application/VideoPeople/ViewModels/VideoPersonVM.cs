using Vora.Application.Libraries.ViewModels;

namespace Vora.Application.VideoPeople.ViewModels;

public class VideoPersonVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public int VideoCount { get; set; }
}

public class VideoPersonDetailsVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public DateOnly? Birthday { get; set; }
    public string? Note { get; set; }
    public List<LibraryItemVM> Videos { get; set; } = [];
}

public class TaggedPersonVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
}
