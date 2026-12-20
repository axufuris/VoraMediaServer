namespace Vora.Application.Thumbnails;

public sealed record ThumbnailSource(Guid PartId, int Tiles, int Columns, int Width, int Height, int IntervalSeconds);
