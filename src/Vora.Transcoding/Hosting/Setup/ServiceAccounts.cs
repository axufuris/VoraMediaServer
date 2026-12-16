using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace Vora.Transcoding.Hosting.Setup;

[SupportedOSPlatform("windows")]
internal static class ServiceAccounts
{
    public const string ServiceLogonRight = "SeServiceLogonRight";

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceChangeConfig = 0x0002;

    public static bool Exists(string serviceName)
    {
        var manager = OpenSCManagerW(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var service = OpenServiceW(manager, serviceName, ServiceQueryStatus);
            if (service != IntPtr.Zero)
            {
                CloseServiceHandle(service);
                return true;
            }
            var error = Marshal.GetLastWin32Error();
            return error == ServiceSecurity.DoesNotExist ? false : throw new Win32Exception(error);
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }
    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const uint PolicyCreateAccount = 0x00000010;
    private const uint PolicyLookupNames = 0x00000800;

    public static string Qualified(string account)
    {
        var name = account.Trim();
        if (name.StartsWith(@".\", StringComparison.Ordinal)) return $@"{Environment.MachineName}\{name[2..]}";
        return name.Contains('\\', StringComparison.Ordinal) || name.Contains('@', StringComparison.Ordinal)
            ? name
            : $@"{Environment.MachineName}\{name}";
    }

    public static SecurityIdentifier SidOf(string account) =>
        (SecurityIdentifier)new NTAccount(Qualified(account)).Translate(typeof(SecurityIdentifier));

    public static void SetLogon(string serviceName, string account, string password)
    {
        var manager = OpenSCManagerW(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var service = OpenServiceW(manager, serviceName, ServiceChangeConfig);
            if (service == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (!ChangeServiceConfigW(service, ServiceNoChange, ServiceNoChange, ServiceNoChange, null, null, IntPtr.Zero, null, Qualified(account), password, null))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    public static void GrantServiceLogon(SecurityIdentifier sid)
    {
        var attributes = new LsaObjectAttributes { Length = Marshal.SizeOf<LsaObjectAttributes>() };
        var system = default(LsaUnicodeString);
        var status = LsaOpenPolicy(ref system, ref attributes, PolicyCreateAccount | PolicyLookupNames, out var policy);
        if (status != 0) throw new Win32Exception((int)LsaNtStatusToWinError(status));
        var right = Marshal.StringToHGlobalUni(ServiceLogonRight);
        try
        {
            var bytes = new byte[sid.BinaryLength];
            sid.GetBinaryForm(bytes, 0);
            var rights = new[]
            {
                new LsaUnicodeString
                {
                    Length = (ushort)(ServiceLogonRight.Length * 2),
                    MaximumLength = (ushort)((ServiceLogonRight.Length + 1) * 2),
                    Buffer = right
                }
            };
            status = LsaAddAccountRights(policy, bytes, rights, 1);
            if (status != 0) throw new Win32Exception((int)LsaNtStatusToWinError(status));
        }
        finally
        {
            Marshal.FreeHGlobal(right);
            LsaClose(policy);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LsaUnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LsaObjectAttributes
    {
        public int Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenServiceW(IntPtr manager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfigW(
        IntPtr service,
        uint serviceType,
        uint startType,
        uint errorControl,
        string? binaryPathName,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? serviceStartName,
        string? password,
        string? displayName);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("advapi32.dll")]
    private static extern uint LsaOpenPolicy(ref LsaUnicodeString systemName, ref LsaObjectAttributes attributes, uint desiredAccess, out IntPtr policy);

    [DllImport("advapi32.dll")]
    private static extern uint LsaAddAccountRights(IntPtr policy, byte[] accountSid, LsaUnicodeString[] rights, uint count);

    [DllImport("advapi32.dll")]
    private static extern uint LsaClose(IntPtr policy);

    [DllImport("advapi32.dll")]
    private static extern uint LsaNtStatusToWinError(uint status);
}
