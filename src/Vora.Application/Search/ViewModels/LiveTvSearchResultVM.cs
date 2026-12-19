using Vora.Application.Iptv;
using Vora.Application.Iptv.Dtos;
using Vora.Application.Iptv.ViewModels;

namespace Vora.Application.Search.ViewModels;

public class LiveTvSearchResultVM
{
    public required IptvChannelVM Channel { get; set; }
    public IptvProgramDto? Program { get; set; }
    public bool IsLive { get; set; }
    public LiveTvSearchMatch Match { get; set; }
    public bool RecordingScheduled { get; set; }
    public Guid? ReminderId { get; set; }
}
