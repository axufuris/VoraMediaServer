namespace Vora.Application.Requests.ViewModels;

public class RequestProviderVM
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string[] MediaTypes { get; set; } = [];
    public int DefaultPort { get; set; }
}
