namespace Vora.Application.Requests.Dtos;

public sealed class CreateReadingRequestDto
{
    public required string Type { get; set; }
    public required string ExternalId { get; set; }
    public string? ProviderId { get; set; }
    public required string Title { get; set; }
    public string? Author { get; set; }
    public int? Year { get; set; }
    public string? CoverUrl { get; set; }
    public bool BothFormats { get; set; }
}
