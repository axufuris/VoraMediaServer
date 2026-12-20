namespace Vora.Application.Iptv.ViewModels;

public class ProgramReminderVM
{
    public Guid Id { get; set; }
    public required IptvChannelVM Channel { get; set; }
    public required string ProgramId { get; set; }
    public required string Title { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public DateTime? NotifiedAt { get; set; }
}
