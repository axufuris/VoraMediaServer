namespace Vora.Application.Streaming.Requests;

public class RemoveHistoryRequest
{
    public const int MaxEntries = 1000;

    public List<Guid> Ids { get; set; } = new();

    public bool IsValid => Ids is { Count: > 0 and <= MaxEntries };
}
