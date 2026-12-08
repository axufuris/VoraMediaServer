namespace Vora.Application.Settings.ViewModels;

public class RemoteAccessStatusVM
{
    public bool IsEnabled { get; set; }
    public bool UpnpSupported { get; set; }
    public string LocalIp { get; set; } = string.Empty;
    public int LocalPort { get; set; }
    public string PublicIp { get; set; } = string.Empty;
    public int PublicPort { get; set; }
    public bool ManuallySpecifyPort { get; set; }
    public string? ExternalUrl { get; set; }
    public bool Reachable { get; set; }
    public string? ReachabilityProblem { get; set; }
    public string AccessUrl { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
}
