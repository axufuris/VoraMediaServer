using Vora.Plugins.Dtos;

namespace Vora.Application.Requests.ViewModels;

public class RequestProgressVM
{
    public RequestStage Stage { get; set; }
    public int? Percent { get; set; }
    public int? Have { get; set; }
    public int? Wanted { get; set; }
    public string? Message { get; set; }

    public static RequestProgressVM From(RequestPartState state) => new()
    {
        Stage = state.Stage,
        Percent = state.Percent,
        Have = state.Have,
        Wanted = state.Wanted,
        Message = state.Message
    };
}

public sealed record RequestSendResult(bool IsSent, string? Message = null);
