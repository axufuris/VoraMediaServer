namespace Vora.Application.Media;

public class TrailerPickVM
{
    public Guid? BackdropExtraId { get; set; }
    public List<TrailerOptionVM> Button { get; set; } = new();
}
