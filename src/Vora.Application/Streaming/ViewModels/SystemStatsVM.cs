namespace Vora.Application.Streaming.ViewModels;

public class SystemStatsVM
{
    public double CpuUsagePercentage { get; set; }
    public double RamUsageGb { get; set; }
    public long DiskTotalBytes { get; set; }
    public long DiskFreeBytes { get; set; }
    public long? AppStorageBytes { get; set; }
    public long? DatabaseBytes { get; set; }
    public DateTime? AppStorageMeasuredAt { get; set; }
}
