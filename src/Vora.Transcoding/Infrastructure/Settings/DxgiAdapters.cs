using System.Runtime.InteropServices;
using Vora.Application.Settings;

namespace Vora.Infrastructure.Settings;

internal sealed record DxgiAdapterDescription(int Index, string Description, uint VendorId, uint Flags);

internal static class DxgiAdapters
{
    private const uint SoftwareAdapterFlag = 2;
    private const uint MicrosoftVendorId = 0x1414;
    private const int EnumAdapters1Slot = 12;
    private const int GetDesc1Slot = 10;
    private const int ReleaseSlot = 2;
    private const int DescriptionChars = 128;
    private const int VendorIdOffset = DescriptionChars * 2;
    private const int FlagsOffset = 304;
    private const int DescriptionSize = 312;
    private const int NotFound = unchecked((int)0x887A0002);
    private const int MaxAdapters = 16;

    private static readonly Guid FactoryInterface = new("770aae78-f26f-4dba-a829-253c83d1b387");

    public static IReadOnlyList<GpuDevice> Discover() => Devices(Describe());

    public static IReadOnlyList<GpuDevice> Devices(IEnumerable<DxgiAdapterDescription> adapters) =>
        adapters
            .Where(adapter => (adapter.Flags & SoftwareAdapterFlag) == 0 && adapter.VendorId != MicrosoftVendorId)
            .Select(adapter => (Adapter: adapter, Vendor: GpuDeviceDiscovery.ParseVendor($"0x{adapter.VendorId:x4}")))
            .Where(found => found.Vendor is GpuVendor.Intel or GpuVendor.Amd)
            .Select(found => new GpuDevice(DxgiAdapter.Id(found.Adapter.Index), Name(found.Adapter.Description, found.Vendor), found.Vendor))
            .ToList();

    private static string Name(string description, GpuVendor vendor) =>
        string.IsNullOrWhiteSpace(description) ? $"{GpuDeviceDiscovery.VendorName(vendor)} GPU" : description.Trim();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1(IntPtr factory, uint index, out IntPtr adapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1(IntPtr adapter, IntPtr description);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint Release(IntPtr unknown);

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

    private static List<DxgiAdapterDescription> Describe()
    {
        var found = new List<DxgiAdapterDescription>();
        if (!OperatingSystem.IsWindows()) return found;

        var riid = FactoryInterface;
        if (CreateDXGIFactory1(ref riid, out var factory) < 0 || factory == IntPtr.Zero) return found;
        var description = Marshal.AllocHGlobal(DescriptionSize);
        try
        {
            var enumerate = Method<EnumAdapters1>(factory, EnumAdapters1Slot);
            for (uint index = 0; index < MaxAdapters; index++)
            {
                var result = enumerate(factory, index, out var adapter);
                if (result == NotFound || result < 0 || adapter == IntPtr.Zero) break;
                try
                {
                    if (Method<GetDesc1>(adapter, GetDesc1Slot)(adapter, description) < 0) continue;
                    found.Add(new DxgiAdapterDescription(
                        (int)index,
                        Marshal.PtrToStringUni(description) ?? string.Empty,
                        (uint)Marshal.ReadInt32(description, VendorIdOffset),
                        (uint)Marshal.ReadInt32(description, FlagsOffset)));
                }
                finally
                {
                    Method<Release>(adapter, ReleaseSlot)(adapter);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(description);
            Method<Release>(factory, ReleaseSlot)(factory);
        }
        return found;
    }

    private static T Method<T>(IntPtr instance, int slot) where T : Delegate
    {
        var table = Marshal.ReadIntPtr(instance);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(table, slot * IntPtr.Size));
    }
}
