namespace Vora.Application.VideoPeople.Requests;

public class CreateVideoPersonRequest
{
    public string Name { get; set; } = string.Empty;
}

public class UpdateVideoPersonRequest
{
    public string Name { get; set; } = string.Empty;
    public DateOnly? Birthday { get; set; }
    public string? Note { get; set; }
}

public class MergeVideoPersonRequest
{
    public Guid DuplicateId { get; set; }
}

public class TagVideoPeopleRequest
{
    public List<Guid> MediaItemIds { get; set; } = [];
    public List<Guid> AddPersonIds { get; set; } = [];
    public List<Guid> RemovePersonIds { get; set; } = [];
}

public class VideoPersonFrameRequest
{
    public Guid MediaItemId { get; set; }
    public double Seconds { get; set; }
    public PictureCrop? Crop { get; set; }
}

public sealed record PictureCrop(double X, double Y, double Width, double Height);
